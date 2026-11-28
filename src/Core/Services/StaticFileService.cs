using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Sdk;

namespace Spectara.Revela.Core.Services;

/// <summary>
/// Service for copying static files from source/_static/ to output root.
/// </summary>
/// <remarks>
/// Static files are copied 1:1 preserving directory structure.
/// Example: source/_static/favicon/favicon.ico → output/favicon/favicon.ico
/// </remarks>
public sealed partial class StaticFileService(ILogger<StaticFileService> logger) : IStaticFileService
{
    /// <inheritdoc />
    public async Task<int> CopyStaticFilesAsync(
        string sourcePath,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourceRoot = Path.GetFullPath(sourcePath);
        var staticRoot = Path.GetFullPath(Path.Combine(sourceRoot, ProjectPaths.Static));
        if (!Directory.Exists(staticRoot))
        {
            LogNoStaticFolder(logger, staticRoot);
            return 0;
        }

        if (!PathContainment.TryValidateContainedPath(sourceRoot, staticRoot, allowContainer: true, out var validatedStaticRoot, out var staticError))
        {
            throw new InvalidOperationException($"Static file source '{staticRoot}' is unsafe: {staticError}");
        }

        if ((File.GetAttributes(validatedStaticRoot) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Static file source '{validatedStaticRoot}' is a reparse point.");
        }

        var outputRoot = Path.GetFullPath(outputPath);
        if (Directory.Exists(outputRoot) && (File.GetAttributes(outputRoot) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Static output path '{outputRoot}' is a reparse point.");
        }

        var rootContainer = Path.GetPathRoot(outputRoot) ?? outputRoot;
        EnsureDirectoryExistsWithinRoot(rootContainer, outputRoot);

        var files = EnumerateSafeStaticFiles(validatedStaticRoot, cancellationToken).ToArray();
        if (files.Length == 0)
        {
            LogNoStaticFiles(logger, validatedStaticRoot);
            return 0;
        }

        LogCopyingStaticFiles(logger, files.Length, validatedStaticRoot);

        var copiedCount = 0;

        foreach (var sourceFile in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!PathContainment.TryValidateContainedPath(validatedStaticRoot, sourceFile, allowContainer: false, out var validatedSourceFile, out _))
            {
                LogSkippedSuspiciousFile(logger, sourceFile);
                continue;
            }

            var relativePath = Path.GetRelativePath(validatedStaticRoot, validatedSourceFile);
            var targetFile = Path.GetFullPath(Path.Combine(outputRoot, relativePath));
            if (!PathContainment.TryValidateContainedPath(outputRoot, targetFile, allowContainer: false, out var validatedTargetFile, out var targetError))
            {
                throw new InvalidOperationException($"Unsafe static output path '{targetFile}' under '{outputRoot}': {targetError}");
            }

            var targetDirectory = Path.GetDirectoryName(validatedTargetFile);
            if (!string.IsNullOrEmpty(targetDirectory))
            {
                EnsureDirectoryExistsWithinRoot(rootContainer, targetDirectory);
            }

            if (File.Exists(validatedTargetFile))
            {
                var targetInfo = new FileInfo(validatedTargetFile);
                if ((targetInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidOperationException($"Target static file '{validatedTargetFile}' is a reparse point.");
                }

                var sourceInfo = new FileInfo(validatedSourceFile);
                if (sourceInfo.Length == targetInfo.Length
                    && sourceInfo.LastWriteTimeUtc <= targetInfo.LastWriteTimeUtc)
                {
                    LogSkippedUnchangedFile(logger, relativePath);
                    continue;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            await CopyFileAsync(validatedSourceFile, validatedTargetFile, cancellationToken);
            LogCopiedFile(logger, relativePath);
            copiedCount++;
        }

        LogCopiedStaticFiles(logger, copiedCount);
        return copiedCount;
    }

    private static IEnumerable<string> EnumerateSafeStaticFiles(string rootPath, CancellationToken cancellationToken)
    {
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = stack.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!PathContainment.TryValidateContainedPath(rootPath, entry, allowContainer: true, out var safeEntry, out _))
                {
                    continue;
                }

                if ((File.GetAttributes(safeEntry) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if (Directory.Exists(safeEntry))
                {
                    stack.Push(safeEntry);
                    continue;
                }

                if (File.Exists(safeEntry))
                {
                    yield return safeEntry;
                }
            }
        }
    }

    private static void EnsureDirectoryExistsWithinRoot(string rootDirectory, string directoryPath)
    {
        var root = PathContainment.Normalize(rootDirectory);
        var directory = Path.GetFullPath(directoryPath);
        if (!PathContainment.TryValidateContainedPath(root, directory, allowContainer: true, out var safeDirectory, out var directoryError))
        {
            throw new InvalidOperationException($"Unsafe path '{directoryPath}' under '{rootDirectory}': {directoryError}");
        }

        if (Directory.Exists(safeDirectory))
        {
            if ((File.GetAttributes(safeDirectory) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException($"Directory '{safeDirectory}' is a reparse point.");
            }

            return;
        }

        var parent = Path.GetDirectoryName(safeDirectory);
        if (!string.IsNullOrEmpty(parent) && !string.Equals(parent, root, PathContainment.GetPathComparison()))
        {
            EnsureDirectoryExistsWithinRoot(root, parent);
        }

        Directory.CreateDirectory(safeDirectory);
        if (!PathContainment.TryValidateContainedPath(root, safeDirectory, allowContainer: true, out var createdDirectory, out var createdError))
        {
            throw new InvalidOperationException($"Unsafe path '{directoryPath}' under '{rootDirectory}': {createdError}");
        }

        if ((File.GetAttributes(createdDirectory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException($"Directory '{createdDirectory}' is a reparse point.");
        }
    }

    private static async Task CopyFileAsync(
        string sourceFile,
        string targetFile,
        CancellationToken cancellationToken)
    {
        const int bufferSize = 81920; // 80KB buffer

        cancellationToken.ThrowIfCancellationRequested();
        await using var sourceStream = new FileStream(
            sourceFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        cancellationToken.ThrowIfCancellationRequested();
        await using var targetStream = new FileStream(
            targetFile,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            bufferSize,
            FileOptions.Asynchronous | FileOptions.WriteThrough);

        cancellationToken.ThrowIfCancellationRequested();
        await sourceStream.CopyToAsync(targetStream, bufferSize, cancellationToken);
    }

    #region Logging

    [LoggerMessage(Level = LogLevel.Debug, Message = "No _static folder found at {Path}")]
    private static partial void LogNoStaticFolder(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "No files in _static folder at {Path}")]
    private static partial void LogNoStaticFiles(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped suspicious static file: {Path}")]
    private static partial void LogSkippedSuspiciousFile(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Copying {Count} static files from {Path}")]
    private static partial void LogCopyingStaticFiles(ILogger logger, int count, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Copied static file: {RelativePath}")]
    private static partial void LogCopiedFile(ILogger logger, string relativePath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped unchanged static file: {RelativePath}")]
    private static partial void LogSkippedUnchangedFile(ILogger logger, string relativePath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Copied {Count} static files to output")]
    private static partial void LogCopiedStaticFiles(ILogger logger, int count);

    #endregion
}
