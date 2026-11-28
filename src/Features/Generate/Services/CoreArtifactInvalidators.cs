using Microsoft.Extensions.Options;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Artifacts;
using Spectara.Revela.Sdk.Services;

namespace Spectara.Revela.Features.Generate.Services;

/// <summary>
/// Removes the scan manifest (<see cref="CoreArtifacts.Manifest"/>, <see cref="ArtifactKind.Cache"/>).
/// </summary>
/// <remarks>The next scan rebuilds it from the source files.</remarks>
internal sealed class ManifestInvalidator(IOptions<ProjectEnvironment> projectEnvironment) : IArtifactInvalidator
{
    public ArtifactId Artifact => CoreArtifacts.Manifest;

    public ArtifactKind Kind => ArtifactKind.Cache;

    public IReadOnlyCollection<ArtifactId> DependsOn { get; } = [];

    public ValueTask<OperationResult> InvalidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var manifestPath = ManifestService.GetManifestPath(projectEnvironment.Value.Path);
        return ValueTask.FromResult(OutputArtifactFiles.DeleteFiles(manifestPath, manifestPath + ".tmp"));
    }
}

/// <summary>
/// Removes the rendered site (<see cref="CoreArtifacts.RenderedSite"/>, <see cref="ArtifactKind.Output"/>):
/// everything in the output directory except the processed images.
/// </summary>
internal sealed class RenderedSiteInvalidator(
    IPathResolver pathResolver,
    IOptions<ProjectEnvironment> projectEnvironment) : IArtifactInvalidator
{
    public ArtifactId Artifact => CoreArtifacts.RenderedSite;

    public ArtifactKind Kind => ArtifactKind.Output;

    public IReadOnlyCollection<ArtifactId> DependsOn { get; } = [];

    public ValueTask<OperationResult> InvalidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outputPath = pathResolver.OutputPath;
        if (!Directory.Exists(outputPath))
        {
            return ValueTask.FromResult(OperationResult.Ok());
        }

        if (!OutputArtifactFiles.TryValidate(outputPath, pathResolver, projectEnvironment, out var failure))
        {
            return ValueTask.FromResult(failure);
        }

        return ValueTask.FromResult(OutputArtifactFiles.Run(() =>
        {
            foreach (var entry in new DirectoryInfo(outputPath).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry is DirectoryInfo && string.Equals(entry.Name, ProcessedImagesInvalidator.ImagesDirectory, StringComparison.Ordinal))
                {
                    continue;
                }

                OutputArtifactFiles.Delete(entry, outputPath);
            }

            OutputArtifactFiles.DeleteIfEmpty(outputPath, outputPath);
        }));
    }
}

/// <summary>
/// Removes the processed images (<see cref="CoreArtifacts.ProcessedImages"/>, <see cref="ArtifactKind.Output"/>):
/// the <c>images</c> folder in the output and the image processing state that describes it.
/// </summary>
internal sealed class ProcessedImagesInvalidator(
    IPathResolver pathResolver,
    IOptions<ProjectEnvironment> projectEnvironment) : IArtifactInvalidator
{
    /// <summary>The folder in the output that holds the image variants.</summary>
    internal const string ImagesDirectory = "images";

    public ArtifactId Artifact => CoreArtifacts.ProcessedImages;

    public ArtifactKind Kind => ArtifactKind.Output;

    public IReadOnlyCollection<ArtifactId> DependsOn { get; } = [];

    public ValueTask<OperationResult> InvalidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outputPath = pathResolver.OutputPath;
        var outputExists = Directory.Exists(outputPath);
        if (outputExists && !OutputArtifactFiles.TryValidate(outputPath, pathResolver, projectEnvironment, out var failure))
        {
            return ValueTask.FromResult(failure);
        }

        return ValueTask.FromResult(OutputArtifactFiles.Run(() =>
        {
            if (outputExists)
            {
                var imagesPath = new DirectoryInfo(Path.Combine(outputPath, ImagesDirectory));
                if (imagesPath.Exists)
                {
                    OutputArtifactFiles.Delete(imagesPath, outputPath);
                }

                OutputArtifactFiles.DeleteIfEmpty(outputPath);
            }

            // The state goes last: while variants remain, it must keep describing them.
            var projectPath = projectEnvironment.Value.Path;
            var statePath = ImageStateStore.GetStatePath(projectPath);
            OutputArtifactFiles.DeleteFile(statePath, projectPath);
            OutputArtifactFiles.DeleteFile(statePath + ".tmp", projectPath);
        }));
    }
}

/// <summary>
/// Deletion helpers shared by the core artifact invalidators.
/// </summary>
internal static class OutputArtifactFiles
{
    /// <summary>
    /// Applies the destructive-path guard to the configured output directory.
    /// </summary>
    public static bool TryValidate(
        string outputPath,
        IPathResolver pathResolver,
        IOptions<ProjectEnvironment> projectEnvironment,
        out OperationResult failure)
    {
        if (DirectoryDeletionGuard.TryValidateOutputDirectory(
                outputPath,
                projectEnvironment.Value.Path,
                pathResolver.SourcePath,
                out var reason))
        {
            failure = OperationResult.Ok();
            return true;
        }

        failure = OperationResult.Fail(reason);
        return false;
    }

    public static OperationResult DeleteFiles(params string[] paths) => Run(() =>
    {
        foreach (var path in paths)
        {
            DeleteFile(path);
        }
    });

    /// <summary>Deletes a file; a missing file or folder is not an error.</summary>
    public static void DeleteFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public static void DeleteFile(string path, string containingDirectory)
    {
        if (!PathContainment.TryValidateContainedPath(
                containingDirectory,
                path,
                allowContainer: false,
                out var safePath,
                out var error))
        {
            throw new InvalidOperationException($"Unsafe output artifact path '{path}': {error}");
        }

        DeleteFile(safePath);
    }

    public static OperationResult Run(Action delete)
    {
        try
        {
            delete();
            return OperationResult.Ok();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return OperationResult.Fail(exception.Message);
        }
    }

    /// <summary>
    /// Deletes a file or folder while validating it stays inside the configured output root.
    /// This rejects descendant links, junctions and reparse points rather than following them.
    /// </summary>
    public static void Delete(FileSystemInfo entry, string outputRoot)
    {
        if (!PathContainment.TryValidateContainedPath(outputRoot, entry.FullName, allowContainer: false, out var safePath, out var error))
        {
            throw new InvalidOperationException($"Unsafe output path '{entry.FullName}': {error}");
        }

        FileSystemInfo safeEntry = entry is DirectoryInfo
            ? new DirectoryInfo(safePath)
            : new FileInfo(safePath);
        if (safeEntry is DirectoryInfo directory)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                directory.Delete(recursive: false);
                return;
            }

            foreach (var child in directory.EnumerateFileSystemInfos())
            {
                Delete(child, outputRoot);
            }

            directory.Delete(recursive: false);
        }
        else
        {
            safeEntry.Delete();
        }
    }

    public static void DeleteIfEmpty(string directory) => DeleteIfEmpty(directory, directory);

    public static void DeleteIfEmpty(string directory, string outputRoot)
    {
        if (!PathContainment.TryValidateContainedPath(outputRoot, directory, allowContainer: true, out var safeDirectory, out var error))
        {
            throw new InvalidOperationException($"Unsafe output directory '{directory}': {error}");
        }

        var info = new DirectoryInfo(safeDirectory);
        if (!info.Exists)
        {
            return;
        }

        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            info.Delete(recursive: false);
            return;
        }

        if (!info.EnumerateFileSystemInfos().Any())
        {
            info.Delete();
        }
    }
}
