using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Extensions.Options;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Generate.Infrastructure;
using Spectara.Revela.Features.Generate.Services;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Configuration;
using Spectara.Revela.Sdk.Output;
using Spectara.Revela.Sdk.Services;
using Spectre.Console;

namespace Spectara.Revela.Features.Generate.Commands;

/// <summary>
/// Intelligently cleans unused image files from the output directory.
/// </summary>
/// <remarks>
/// <para>
/// Unlike 'clean output' which deletes everything, this command selectively removes:
/// </para>
/// <list type="bullet">
///   <item><description>Orphaned folders - images no longer in manifest (source was deleted)</description></item>
///   <item><description>Unused sizes - widths not in current theme config</description></item>
///   <item><description>Unused formats - formats disabled in current project config</description></item>
/// </list>
/// <para>
/// This is useful after changing image configuration (formats/sizes) without
/// wanting to regenerate all images.
/// </para>
/// <para>
/// <strong>Important:</strong> Run 'revela generate scan' first to ensure the manifest
/// reflects the current source directory state.
/// </para>
/// </remarks>
internal sealed partial class CleanImagesCommand(
    ILogger<CleanImagesCommand> logger,
    IPathResolver pathResolver,
    IManifestRepository manifestRepository,
    IImageSizesProvider imageSizesProvider,
    IOptionsMonitor<GenerateConfig> generateConfig,
    IOptions<ProjectEnvironment> projectEnvironment) : IPipelineStep
{
    // ── IPipelineStep (service-level, no UI) ──

    string IPipelineStep.Category => PipelineCategories.Clean;

    string IPipelineStep.Name => "images";


    async ValueTask<OperationResult> IPipelineStep.ExecuteAsync(CancellationToken cancellationToken)
    {
        if (!TryValidateOutputPath(out var unsafeReason))
        {
            return OperationResult.Fail(unsafeReason);
        }

        await manifestRepository.LoadAsync(cancellationToken);

        if (!Directory.Exists(ImagesPath))
        {
            return OperationResult.Ok();
        }

        if (!TryValidateImagesPath(out unsafeReason))
        {
            return OperationResult.Fail(unsafeReason);
        }

        var activeFormats = generateConfig.CurrentValue.Images.GetActiveFormats();
        if (activeFormats.Count == 0)
        {
            return OperationResult.Fail("No image formats configured");
        }

        var validImageNames = BuildValidImageNames();
        if (validImageNames.Count == 0)
        {
            return OperationResult.Fail("Manifest contains no images — run scan first");
        }

        if (!TryGetConfiguredSizes(out var configuredSizes, out var sizesError))
        {
            return OperationResult.Fail(sizesError);
        }

        var analysis = AnalyzeImagesDirectory(validImageNames, activeFormats.Keys, configuredSizes, cancellationToken);

        if (analysis.IsEmpty)
        {
            return OperationResult.Ok();
        }

        PerformCleanup(analysis, cancellationToken);
        return OperationResult.Ok();
    }

    // ── CLI command ──

    /// <summary>Images subdirectory within output.</summary>
    private const string ImagesDirectory = "images";

    /// <summary>Gets full path to images output directory.</summary>
    private string ImagesPath => Path.Combine(pathResolver.OutputPath, ImagesDirectory);

    /// <summary>
    /// Refuses to clean when the configured output overlaps project data, because
    /// orphaned folders are deleted recursively.
    /// </summary>
    private bool TryValidateOutputPath([NotNullWhen(false)] out string? unsafeReason)
    {
        if (DirectoryDeletionGuard.TryValidateOutputDirectory(
            pathResolver.OutputPath,
            projectEnvironment.Value.Path,
            pathResolver.SourcePath,
            out unsafeReason))
        {
            return true;
        }

        LogUnsafeOutputPath(logger, unsafeReason);
        return false;
    }

    private bool TryValidateImagesPath([NotNullWhen(false)] out string? unsafeReason)
    {
        if (PathContainment.TryValidateContainedPath(
                pathResolver.OutputPath,
                ImagesPath,
                allowContainer: false,
                out _,
                out unsafeReason))
        {
            return true;
        }

        LogUnsafeOutputPath(logger, unsafeReason);
        return false;
    }

    /// <summary>
    /// Creates the CLI command.
    /// </summary>
    public Command Create()
    {
        var command = new Command("images", "Clean unused image files (orphaned, wrong sizes/formats)");

        var dryRunOption = new Option<bool>("--dry-run", "-d")
        {
            Description = "Show what would be deleted without actually deleting"
        };
        command.Options.Add(dryRunOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var dryRun = parseResult.GetValue(dryRunOption);
            return await ExecuteAsync(dryRun, cancellationToken);
        });

        return command;
    }

    /// <inheritdoc />
    public Task<int> ExecuteAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(dryRun: false, cancellationToken);

    private async Task<int> ExecuteAsync(bool dryRun, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateOutputPath(out var unsafeReason))
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Error} {Markup.Escape(unsafeReason)}");
            AnsiConsole.MarkupLine("[dim]Check 'paths.output' in project.json. Nothing was deleted.[/]");
            return 1;
        }

        // Load manifest first
        await manifestRepository.LoadAsync(cancellationToken);

        // Check if images directory exists
        if (!Directory.Exists(ImagesPath))
        {
            AnsiConsole.MarkupLine("[dim]No images directory found - nothing to clean[/]");
            return 0;
        }

        if (!TryValidateImagesPath(out unsafeReason))
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Error} {Markup.Escape(unsafeReason)}");
            return 1;
        }

        // Get current configuration
        var activeFormats = generateConfig.CurrentValue.Images.GetActiveFormats();
        if (activeFormats.Count == 0)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Warning} No image formats configured - run 'revela config image' first");
            return 1;
        }

        // Build set of valid image names from manifest
        var validImageNames = BuildValidImageNames();

        // Safety check: warn if manifest is empty but images exist
        if (validImageNames.Count == 0)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Warning} Manifest contains no images - run 'revela generate scan' first");
            AnsiConsole.MarkupLine("[dim]This prevents accidentally deleting all images when manifest is empty.[/]");
            return 1;
        }

        if (!TryGetConfiguredSizes(out var configuredSizes, out var sizesError))
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Error} {Markup.Escape(sizesError)}");
            return 1;
        }

        // Analyze what needs to be cleaned
        var analysis = AnalyzeImagesDirectory(validImageNames, activeFormats.Keys, configuredSizes, cancellationToken);

        if (analysis.IsEmpty)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Success} Images directory is clean - nothing to remove");
            return 0;
        }

        // Display what will be cleaned
        DisplayAnalysis(analysis, dryRun);

        if (dryRun)
        {
            AnsiConsole.MarkupLine($"\n[dim]Dry run - no files were deleted. Remove --dry-run to delete.[/]");
            return 0;
        }

        // Perform cleanup
        var result = PerformCleanup(analysis, cancellationToken);

        // Display summary
        DisplaySummary(result);

        return 0;
    }

    private bool TryGetConfiguredSizes(
        [NotNullWhen(true)] out IReadOnlyList<int>? sizes,
        [NotNullWhen(false)] out string? error)
    {
        try
        {
            sizes = imageSizesProvider.GetSizes();
            error = null;
            return true;
        }
        catch (InvalidOperationException exception)
        {
            sizes = null;
            error = exception.Message;
            return false;
        }
    }

    /// <summary>
    /// Builds a set of valid image slugs from the manifest.
    /// </summary>
    /// <remarks>
    /// Slugs include gallery path (e.g., "events/fireworks/029081") to match
    /// the nested output directory structure.
    /// </remarks>
    private HashSet<string> BuildValidImageNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (sourcePath, _) in manifestRepository.Images)
        {
            var slug = UrlBuilder.ToImageSlug(sourcePath);
            names.Add(slug);
        }

        LogValidImagesFound(logger, names.Count);
        return names;
    }

    /// <summary>
    /// Analyzes the images directory to find files that should be cleaned.
    /// </summary>
    private CleanAnalysis AnalyzeImagesDirectory(
        HashSet<string> validImageSlugs,
        IEnumerable<string> activeFormats,
        IReadOnlyList<int> configuredSizes,
        CancellationToken cancellationToken)
    {
        var orphanedFolders = new List<CleanItem>();
        var unusedSizeFiles = new List<CleanItem>();
        var unusedFormatFiles = new List<CleanItem>();

        var activeFormatSet = new HashSet<string>(activeFormats, StringComparer.OrdinalIgnoreCase);
        var configuredSizeSet = new HashSet<int>(configuredSizes);

        // Build lookup for per-image sizes using slugs (includes original size)
        var imageSizesLookup = manifestRepository.Images.ToDictionary(
            kvp => UrlBuilder.ToImageSlug(kvp.Key),
            kvp => new HashSet<int>(kvp.Value.Sizes),
            StringComparer.OrdinalIgnoreCase);

        // Find leaf image directories (contain {size}.{format} files, no subdirectories with images)
        foreach (var leafDir in FindLeafImageDirectories(ImagesPath))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Compute relative slug from the images base path
            var relativePath = Path.GetRelativePath(ImagesPath, leafDir).Replace('\\', '/');

            // Check if this folder is orphaned (not in manifest)
            if (!validImageSlugs.Contains(relativePath))
            {
                var (fileCount, totalSize) = GetDirectoryStats(leafDir);
                orphanedFolders.Add(new CleanItem(leafDir, totalSize, fileCount, IsDirectory: true));
                LogOrphanedFolder(logger, relativePath);
                continue;
            }

            // Get allowed sizes for this specific image
            var allowedSizes = imageSizesLookup.GetValueOrDefault(relativePath) ?? configuredSizeSet;

            // Check individual files in non-orphaned folders
            foreach (var file in Directory.EnumerateFiles(leafDir))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fileName = Path.GetFileName(file);
                var extension = Path.GetExtension(file).TrimStart('.');

                // Parse size from filename (e.g., "640.jpg" → 640)
                var sizeStr = Path.GetFileNameWithoutExtension(fileName);
                if (!int.TryParse(sizeStr, out var size))
                {
                    // Non-standard filename, skip
                    continue;
                }

                var fileSize = new FileInfo(file).Length;

                // Check format first (higher priority) - case-insensitive comparison
                if (!activeFormatSet.Contains(extension))
                {
                    unusedFormatFiles.Add(new CleanItem(file, fileSize, 1, IsDirectory: false));
                    LogUnusedFormat(logger, fileName, extension);
                    continue;
                }

                // Check size (must be in configured sizes OR in image's allowed sizes)
                if (!configuredSizeSet.Contains(size) && !allowedSizes.Contains(size))
                {
                    unusedSizeFiles.Add(new CleanItem(file, fileSize, 1, IsDirectory: false));
                    LogUnusedSize(logger, fileName, size);
                }
            }
        }

        return new CleanAnalysis(orphanedFolders, unusedSizeFiles, unusedFormatFiles);
    }

    /// <summary>
    /// Finds leaf image directories that contain variant files ({size}.{format}).
    /// </summary>
    /// <remarks>
    /// A leaf directory is one that contains files matching the pattern {number}.{ext}
    /// (e.g., "640.jpg", "1920.avif"). This handles both flat and nested gallery structures.
    /// </remarks>
    private static IEnumerable<string> FindLeafImageDirectories(string imagesPath)
    {
        if (!Directory.Exists(imagesPath))
        {
            yield break;
        }

        foreach (var dir in Directory.EnumerateDirectories(
                     imagesPath,
                     "*",
                     new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         AttributesToSkip = FileAttributes.ReparsePoint
                     }))
        {
            // A leaf directory contains image variant files (e.g., 640.jpg)
            // and has no subdirectories containing variants themselves
            var hasVariantFiles = Directory.EnumerateFiles(dir)
                .Any(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out _));

            if (hasVariantFiles)
            {
                yield return dir;
            }
        }
    }

    /// <summary>
    /// Displays the analysis results.
    /// </summary>
    private static void DisplayAnalysis(CleanAnalysis analysis, bool dryRun)
    {
        var verb = dryRun ? "Would delete" : "Will delete";

        if (analysis.OrphanedFolders.Count > 0)
        {
            AnsiConsole.MarkupLine($"\n[yellow]Orphaned folders[/] (source images deleted):");
            foreach (var item in analysis.OrphanedFolders.Take(10))
            {
                var name = Path.GetFileName(item.Path);
                AnsiConsole.MarkupLine($"  [dim]•[/] {name}/ ({item.FileCount} files, {FormatSize(item.Size)})");
            }

            if (analysis.OrphanedFolders.Count > 10)
            {
                AnsiConsole.MarkupLine($"  [dim]... and {analysis.OrphanedFolders.Count - 10} more[/]");
            }
        }

        if (analysis.UnusedSizeFiles.Count > 0)
        {
            AnsiConsole.MarkupLine($"\n[yellow]Unused sizes[/] (not in current config):");
            var grouped = analysis.UnusedSizeFiles
                .GroupBy(f => int.Parse(Path.GetFileNameWithoutExtension(Path.GetFileName(f.Path)), CultureInfo.InvariantCulture))
                .OrderBy(g => g.Key);

            foreach (var group in grouped)
            {
                var totalSize = group.Sum(f => f.Size);
                AnsiConsole.MarkupLine($"  [dim]•[/] {group.Key}px: {group.Count()} files ({FormatSize(totalSize)})");
            }
        }

        if (analysis.UnusedFormatFiles.Count > 0)
        {
            AnsiConsole.MarkupLine($"\n[yellow]Unused formats[/] (disabled in config):");
            var grouped = analysis.UnusedFormatFiles
                .GroupBy(f => Path.GetExtension(f.Path).TrimStart('.'), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var totalSize = group.Sum(f => f.Size);
                AnsiConsole.MarkupLine($"  [dim]•[/] .{group.Key}: {group.Count()} files ({FormatSize(totalSize)})");
            }
        }

        AnsiConsole.MarkupLine($"\n[bold]{verb}:[/] {analysis.TotalFileCount} files ({FormatSize(analysis.TotalSize)})");
    }

    /// <summary>
    /// Performs the actual cleanup.
    /// </summary>
    private CleanResult PerformCleanup(CleanAnalysis analysis, CancellationToken cancellationToken)
    {
        var deletedFiles = 0;
        var deletedSize = 0L;
        var errors = 0;

        // Delete orphaned folders first (entire directories)
        foreach (var folder in analysis.OrphanedFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                OutputArtifactFiles.Delete(new DirectoryInfo(folder.Path), pathResolver.OutputPath);
                deletedFiles += folder.FileCount;
                deletedSize += folder.Size;
                LogFolderDeleted(logger, folder.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogDeleteFailed(logger, folder.Path, ex);
                errors++;
            }
        }

        // Delete individual files (unused sizes/formats)
        var filesToDelete = analysis.UnusedSizeFiles.Concat(analysis.UnusedFormatFiles);
        var affectedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in filesToDelete)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var directory = Path.GetDirectoryName(file.Path);
                if (directory != null)
                {
                    affectedDirectories.Add(directory);
                }

                OutputArtifactFiles.Delete(new FileInfo(file.Path), pathResolver.OutputPath);
                deletedFiles++;
                deletedSize += file.Size;
                LogFileDeleted(logger, file.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogDeleteFailed(logger, file.Path, ex);
                errors++;
            }
        }

        // Clean up empty directories
        var emptyDirsDeleted = 0;
        foreach (var dir in affectedDirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                try
                {
                    OutputArtifactFiles.DeleteIfEmpty(dir, pathResolver.OutputPath);
                    emptyDirsDeleted++;
                    LogEmptyFolderDeleted(logger, dir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    LogDeleteFailed(logger, dir, ex);
                }
            }
        }

        return new CleanResult(deletedFiles, deletedSize, emptyDirsDeleted, errors);
    }

    /// <summary>
    /// Displays the cleanup summary.
    /// </summary>
    private static void DisplaySummary(CleanResult result)
    {
        if (result.DeletedFiles > 0)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Success} Deleted [cyan]{result.DeletedFiles}[/] files ({FormatSize(result.DeletedSize)})");
        }

        if (result.EmptyFoldersDeleted > 0)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Success} Removed [cyan]{result.EmptyFoldersDeleted}[/] empty folder(s)");
        }

        if (result.Errors > 0)
        {
            AnsiConsole.MarkupLine($"{OutputMarkers.Warning} [yellow]{result.Errors}[/] item(s) could not be deleted");
        }
    }

    private static (int fileCount, long totalSize) GetDirectoryStats(string path)
    {
        var files = Directory.GetFiles(
            path,
            "*",
            new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            });
        var totalSize = files.Sum(f => new FileInfo(f).Length);
        return (files.Length, totalSize);
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.InvariantCulture, "{0} B", bytes),
        < 1024 * 1024 => string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", bytes / 1024.0),
        < 1024 * 1024 * 1024 => string.Format(CultureInfo.InvariantCulture, "{0:0.#} MB", bytes / (1024.0 * 1024.0)),
        _ => string.Format(CultureInfo.InvariantCulture, "{0:0.##} GB", bytes / (1024.0 * 1024.0 * 1024.0))
    };

    #region Logging

    [LoggerMessage(Level = LogLevel.Debug, Message = "Found {Count} valid images in manifest")]
    private static partial void LogValidImagesFound(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Orphaned folder: {FolderName}")]
    private static partial void LogOrphanedFolder(ILogger logger, string folderName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Unused format: {FileName} (format: {Format})")]
    private static partial void LogUnusedFormat(ILogger logger, string fileName, string format);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Unused size: {FileName} (size: {Size}px)")]
    private static partial void LogUnusedSize(ILogger logger, string fileName, int size);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Deleted folder: {Path}")]
    private static partial void LogFolderDeleted(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Deleted file: {Path}")]
    private static partial void LogFileDeleted(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Removed empty folder: {Path}")]
    private static partial void LogEmptyFolderDeleted(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to delete {Path}")]
    private static partial void LogDeleteFailed(ILogger logger, string path, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unsafe output path: {Reason}")]
    private static partial void LogUnsafeOutputPath(ILogger logger, string reason);

    #endregion
}

/// <summary>
/// Item to be cleaned (file or directory).
/// </summary>
internal sealed record CleanItem(string Path, long Size, int FileCount, bool IsDirectory);

/// <summary>
/// Analysis result of what needs to be cleaned.
/// </summary>
internal sealed record CleanAnalysis(
    List<CleanItem> OrphanedFolders,
    List<CleanItem> UnusedSizeFiles,
    List<CleanItem> UnusedFormatFiles)
{
    public bool IsEmpty => OrphanedFolders.Count == 0 && UnusedSizeFiles.Count == 0 && UnusedFormatFiles.Count == 0;
    public int TotalFileCount => OrphanedFolders.Sum(f => f.FileCount) + UnusedSizeFiles.Count + UnusedFormatFiles.Count;
    public long TotalSize => OrphanedFolders.Sum(f => f.Size) + UnusedSizeFiles.Sum(f => f.Size) + UnusedFormatFiles.Sum(f => f.Size);
}

/// <summary>
/// Result of the cleanup operation.
/// </summary>
internal sealed record CleanResult(int DeletedFiles, long DeletedSize, int EmptyFoldersDeleted, int Errors);

