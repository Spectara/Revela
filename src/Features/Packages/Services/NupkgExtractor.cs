using System.IO.Compression;
using NuGet.Frameworks;
using NuGet.Packaging;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Packages.Logging;

namespace Spectara.Revela.Features.Packages.Services;

/// <summary>
/// Extracts NuGet packages (.nupkg) to the plugin directory.
/// </summary>
/// <remarks>
/// Handles the low-level extraction of plugin files from .nupkg archives.
/// Each plugin is installed into its own subdirectory for isolation.
/// </remarks>
public sealed class NupkgExtractor(ILogger<NupkgExtractor> logger)
{
    internal NupkgExtractor(ILogger<NupkgExtractor> logger, PackageSizeLimits sizeLimits)
        : this(logger) =>
        this.sizeLimits = sizeLimits;

    private readonly PackageSizeLimits sizeLimits = PackageSizeLimits.Default;

    /// <summary>
    /// Extracts a .nupkg file into its own subdirectory of the target directory.
    /// </summary>
    /// <param name="nupkgPath">Path to the .nupkg file.</param>
    /// <param name="targetDir">Root plugin directory (e.g., plugins/).</param>
    /// <param name="requiredPackageType">
    /// Package type the nuspec must declare, checked before anything is written; <c>null</c> accepts any type.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see cref="PackageInstalled"/> with the package (ID, exact version, nuspec package types),
    /// <see cref="PackageWrongPackageType"/> without writing files, or <see cref="PackageInstallFailed"/>.
    /// </returns>
    public async Task<PackageInstallResult> ExtractAsync(
        string nupkgPath,
        string targetDir,
        string? requiredPackageType,
        CancellationToken cancellationToken) =>
        await ExtractAsync(
            nupkgPath,
            targetDir,
            requiredPackageType,
            expectedPackageId: null,
            expectedVersion: null,
            cancellationToken);

    internal async Task<PackageInstallResult> ExtractAsync(
        string nupkgPath,
        string targetDir,
        string? requiredPackageType,
        string? expectedPackageId,
        NuGet.Versioning.NuGetVersion? expectedVersion,
        CancellationToken cancellationToken)
    {
        var packageFile = new FileInfo(nupkgPath);
        if (!packageFile.Exists || packageFile.Length > sizeLimits.MaxCompressedBytes)
        {
            throw new InvalidDataException(
                $"Package is missing or exceeds the maximum compressed size of {sizeLimits.MaxCompressedBytes} bytes.");
        }

        using (var sizeArchive = await ZipFile.OpenReadAsync(nupkgPath, cancellationToken))
        {
            ValidateArchiveSize(sizeArchive);
        }

        using var packageReader = new PackageArchiveReader(nupkgPath);
        var identity = await packageReader.GetIdentityAsync(cancellationToken);
        if ((expectedPackageId is not null
                && !identity.Id.Equals(expectedPackageId, StringComparison.OrdinalIgnoreCase))
            || (expectedVersion is not null && identity.Version != expectedVersion))
        {
            throw new InvalidDataException(
                $"Returned archive identity '{identity.Id} {identity.Version}' does not match the requested package.");
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.ExtractingPackage(identity.Id, identity.Version.ToString());
        }

        var nuspecReader = await packageReader.GetNuspecReaderAsync(cancellationToken);
        var package = new InstalledPackage(
            identity.Id,
            identity.Version.ToNormalizedString(),
            [.. nuspecReader.GetPackageTypes().Select(pt => pt.Name)]);
        if (requiredPackageType is not null
            && !package.PackageTypes.Contains(requiredPackageType, StringComparer.OrdinalIgnoreCase))
        {
            logger.WrongPackageType(identity.Id, requiredPackageType);
            return new PackageWrongPackageType(package);
        }

        var libItems = await packageReader.GetLibItemsAsync(cancellationToken);
        var hostFramework = NuGetFramework.ParseFrameworkName(
            AppContext.TargetFrameworkName ?? throw new InvalidOperationException("The host target framework is not available."),
            DefaultFrameworkNameProvider.Instance);
        var nearestFramework = new FrameworkReducer().GetNearest(hostFramework, libItems.Select(g => g.TargetFramework));
        var targetGroup = libItems.FirstOrDefault(g => g.TargetFramework.Equals(nearestFramework));

        if (targetGroup is null || !targetGroup.Items.Any())
        {
            logger.NoCompatibleLibs(identity.Id);
            return new PackageInstallFailed();
        }

        var targetDirFull = Path.GetFullPath(targetDir);
        var pluginDir = Path.Combine(targetDirFull, identity.Id);
        if (!PackageIdRules.IsValid(identity.Id) || !PathContainment.IsStrictlyInside(targetDirFull, pluginDir))
        {
            logger.InvalidPackageId(identity.Id);
            return new PackageInstallFailed();
        }

        var pluginDirFull = Path.GetFullPath(pluginDir);
        if (!PathContainment.TryValidateContainedPath(targetDirFull, pluginDirFull, allowContainer: true, out var safePluginDir, out _))
        {
            logger.InvalidPackageId(identity.Id);
            return new PackageInstallFailed();
        }

        if (Directory.Exists(safePluginDir) && (File.GetAttributes(safePluginDir) & FileAttributes.ReparsePoint) != 0)
        {
            logger.InvalidPackageId(identity.Id);
            return new PackageInstallFailed();
        }

        using var archive = await ZipFile.OpenReadAsync(nupkgPath, cancellationToken);
        var stagingDir = Directory.CreateTempSubdirectory("revela-package-").FullName;
        var commitDir = Path.Combine(targetDirFull, $".revela-package-{identity.Id}-{Guid.NewGuid():N}");
        try
        {
            var fileCount = 0;
            foreach (var item in targetGroup.Items)
            {
                var entry = archive.GetEntry(item);
                if (entry is null)
                {
                    continue;
                }

                var fileName = Path.GetFileName(item);
                if (string.IsNullOrEmpty(fileName) || fileName.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(fileName))
                {
                    logger.SkippedSuspiciousEntry(item);
                    continue;
                }

                var destPath = Path.GetFullPath(Path.Combine(safePluginDir, fileName));
                if (!PathContainment.TryValidateContainedPath(targetDirFull, destPath, allowContainer: false, out _, out _))
                {
                    logger.SkippedSuspiciousEntry(item);
                    continue;
                }

                await using var entryStream = await entry.OpenAsync(cancellationToken);
                await using var fileStream = new FileStream(
                    Path.Combine(stagingDir, fileName),
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 65536,
                    useAsync: true);
                await CopyEntryAsync(entryStream, fileStream, entry.Name, cancellationToken);
                fileCount++;
            }

            if (fileCount == 0)
            {
                logger.NoFilesExtracted(identity.Id);
                return new PackageInstallFailed();
            }

            cancellationToken.ThrowIfCancellationRequested();
            var rootContainer = Path.GetPathRoot(targetDirFull) ?? targetDirFull;
            EnsureDirectoryExistsWithinRoot(rootContainer, targetDirFull);
            EnsureDirectoryExistsWithinRoot(rootContainer, commitDir);
            foreach (var stagedFile in Directory.EnumerateFiles(stagingDir))
            {
                var fileName = Path.GetFileName(stagedFile)
                    ?? throw new InvalidOperationException($"Stage entry in '{stagingDir}' is missing a file name.");
                var commitFile = Path.Combine(commitDir, fileName);
                if (!PathContainment.TryValidateContainedPath(targetDirFull, commitFile, allowContainer: false, out var safeCommitFile, out var commitError))
                {
                    throw new InvalidOperationException($"Unsafe package destination '{commitFile}' under '{targetDirFull}': {commitError}");
                }

                var commitDirectory = Path.GetDirectoryName(safeCommitFile);
                if (!string.IsNullOrEmpty(commitDirectory))
                {
                    EnsureDirectoryExistsWithinRoot(rootContainer, commitDirectory);
                }

                File.Copy(stagedFile, safeCommitFile, overwrite: true);
            }

            CommitDirectoryReplacement(targetDirFull, safePluginDir, commitDir);
            logger.PackageExtracted(identity.Id, fileCount);
            return new PackageInstalled(package);
        }
        finally
        {
            Directory.Delete(stagingDir, recursive: true);
            if (Directory.Exists(commitDir))
            {
                Directory.Delete(commitDir, recursive: true);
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

    private static void CommitDirectoryReplacement(string targetRoot, string finalDirectory, string stagedDirectory)
    {
        if (!PathContainment.TryValidateContainedPath(targetRoot, finalDirectory, allowContainer: true, out var safeFinalDirectory, out var finalError))
        {
            throw new InvalidOperationException($"Unsafe final install directory '{finalDirectory}' under '{targetRoot}': {finalError}");
        }

        if (!PathContainment.TryValidateContainedPath(targetRoot, stagedDirectory, allowContainer: true, out var safeStagedDirectory, out var stagedError))
        {
            throw new InvalidOperationException($"Unsafe staged install directory '{stagedDirectory}' under '{targetRoot}': {stagedError}");
        }

        if (File.Exists(safeFinalDirectory))
        {
            throw new InvalidOperationException($"Install target '{safeFinalDirectory}' is a file and cannot be replaced.");
        }

        if (Directory.Exists(safeFinalDirectory))
        {
            var finalAttributes = File.GetAttributes(safeFinalDirectory);
            if ((finalAttributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException($"Install target '{safeFinalDirectory}' is a reparse point.");
            }

            var backupDirectory = Path.Combine(targetRoot, $".{Path.GetFileName(safeFinalDirectory)}.backup-{Guid.NewGuid():N}");
            if (!PathContainment.TryValidateContainedPath(targetRoot, backupDirectory, allowContainer: false, out var safeBackupDirectory, out var backupError))
            {
                throw new InvalidOperationException($"Unsafe package backup path '{backupDirectory}' under '{targetRoot}': {backupError}");
            }

            Directory.Move(safeFinalDirectory, safeBackupDirectory);
            try
            {
                Directory.Move(safeStagedDirectory, safeFinalDirectory);
            }
            catch
            {
                Directory.Move(safeBackupDirectory, safeFinalDirectory);
                throw;
            }

            Directory.Delete(safeBackupDirectory, recursive: true);
            return;
        }

        Directory.Move(safeStagedDirectory, safeFinalDirectory);
    }

    private void ValidateArchiveSize(ZipArchive archive)
    {
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length < 0
                || entry.Length > sizeLimits.MaxExpandedEntryBytes
                || total > sizeLimits.MaxExpandedTotalBytes - entry.Length)
            {
                throw new InvalidDataException(
                    $"Package entry '{entry.FullName}' exceeds the expanded package size limits.");
            }

            total += entry.Length;
        }
    }

    private async Task CopyEntryAsync(
        Stream source,
        Stream destination,
        string entryName,
        CancellationToken cancellationToken)
    {
        long copied = 0;
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return;
            }

            if (copied > sizeLimits.MaxExpandedEntryBytes - read)
            {
                throw new InvalidDataException(
                    $"Package entry '{entryName}' expanded beyond the maximum entry size.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            copied += read;
        }
    }
}
