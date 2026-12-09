using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Versioning;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Packages.Services;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Commands.Packages;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class NupkgExtractorTests
{
    [TestMethod]
    [DataRow("../escaped")]
    [DataRow("..")]
    [DataRow("nested/escaped")]
    public async Task ExtractAsync_UnsafePackageIdInNuspec_FailsWithoutWritingOutsideTarget(string nuspecId)
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            _ = Directory.CreateDirectory(targetDir);
            var nupkg = TestPackageFactory.CreateRawPackage(Path.Combine(root, "crafted.nupkg"), nuspecId);
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            // No required type: the crafted nuspec declares none, so the ID check is what rejects it.
            var result = await extractor.ExtractAsync(nupkg, targetDir, requiredPackageType: null, CancellationToken.None);

            Assert.IsTrue(result is PackageInstallFailed);
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "escaped")));
            Assert.IsEmpty(Directory.GetFileSystemEntries(targetDir));
            Assert.IsEmpty(Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_ValidPackage_ExtractsIntoPackageSubdirectory()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreatePackage(Path.Combine(root, "feed"), "Spectara.Revela.Plugins.Fixture", "1.0.0");
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            var result = await extractor.ExtractAsync(nupkg, targetDir, PackageIds.PluginPackageType, CancellationToken.None);

            Assert.IsTrue(result is PackageInstalled);
            Assert.IsTrue(File.Exists(Path.Combine(targetDir, "Spectara.Revela.Plugins.Fixture", "Spectara.Revela.Plugins.Fixture.dll")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExtractAsync_InstallRootUnderLinkedParent_CommitsPackageInSelectedDirectory(bool replaceExisting)
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        var link = Path.Combine(root, "linked");
        try
        {
            var storage = Path.Combine(root, "storage");
            Directory.CreateDirectory(storage);
            try
            {
                DirectoryLinkTestHelper.Create(link, storage);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var targetDir = Path.Combine(link, "plugins");
            var physicalInstall = Path.Combine(storage, "plugins", "Example.Plugin");
            var oldLibrary = Path.Combine(physicalInstall, "old.dll");
            if (replaceExisting)
            {
                Directory.CreateDirectory(physicalInstall);
                await File.WriteAllTextAsync(oldLibrary, "old plugin");
            }

            var nupkg = TestPackageFactory.CreateRawPackage(Path.Combine(root, "fixture.nupkg"), "Example.Plugin");
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            var result = await extractor.ExtractAsync(nupkg, targetDir, requiredPackageType: null, CancellationToken.None);

            Assert.IsTrue(result is PackageInstalled);
            Assert.AreEqual("payload-for-net11.0", await File.ReadAllTextAsync(Path.Combine(physicalInstall, "Payload.dll")));
            Assert.IsFalse(File.Exists(oldLibrary));
            Assert.HasCount(1, Directory.GetFileSystemEntries(targetDir));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("net12.0|net11.0|net10.0", "net11.0")]
    [DataRow("net10.0|net11.0", "net11.0")]
    [DataRow("net12.0|net10.0", "net10.0")]
    [DataRow("netstandard2.1|net10.0", "net10.0")]
    public async Task ExtractAsync_MultipleFrameworks_SelectsNearestCompatible(string frameworks, string expected)
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "frameworks.nupkg"),
                "Example.Plugin",
                frameworks: frameworks.Split('|'));
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            var result = await extractor.ExtractAsync(nupkg, targetDir, requiredPackageType: null, CancellationToken.None);

            Assert.IsTrue(result is PackageInstalled);
            Assert.AreEqual(
                $"payload-for-{expected}",
                await File.ReadAllTextAsync(Path.Combine(targetDir, "Example.Plugin", "Payload.dll")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_FutureFrameworkOnly_FailsWithoutInstalling()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "future.nupkg"),
                "Example.Plugin",
                frameworks: ["net12.0"]);
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            var result = await extractor.ExtractAsync(nupkg, targetDir, requiredPackageType: null, CancellationToken.None);

            Assert.IsTrue(result is PackageInstallFailed);
            Assert.IsFalse(Directory.Exists(Path.Combine(targetDir, "Example.Plugin")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_ArchiveExceedsCompressedLimit_FailsBeforeCreatingTarget()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "compressed.nupkg"),
                "Example.Plugin");
            var limits = new PackageSizeLimits
            {
                MaxCompressedBytes = new FileInfo(nupkg).Length - 1
            };
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance, limits);

            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => extractor.ExtractAsync(
                    nupkg,
                    targetDir,
                    requiredPackageType: null,
                    CancellationToken.None));

            Assert.IsFalse(Directory.Exists(targetDir));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_ArchiveExceedsExpandedAggregateLimit_FailsWithoutWriting()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "expanded.nupkg"),
                "Example.Plugin");
            var extractor = new NupkgExtractor(
                NullLogger<NupkgExtractor>.Instance,
                new PackageSizeLimits
                {
                    MaxExpandedEntryBytes = 1024,
                    MaxExpandedTotalBytes = 1
                });

            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => extractor.ExtractAsync(
                    nupkg,
                    targetDir,
                    requiredPackageType: null,
                    CancellationToken.None));

            Assert.IsFalse(Directory.Exists(targetDir));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExtractAsync_ArchiveContainsEntryAboveLimit_FailsWithoutStaging()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "entry.nupkg"),
                "Example.Plugin");
            var stagingBefore = Directory.GetDirectories(Path.GetTempPath(), "revela-package-*");
            var extractor = new NupkgExtractor(
                NullLogger<NupkgExtractor>.Instance,
                new PackageSizeLimits
                {
                    MaxExpandedEntryBytes = 8,
                    MaxExpandedTotalBytes = long.MaxValue
                });

            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => extractor.ExtractAsync(
                    nupkg,
                    targetDir,
                    requiredPackageType: null,
                    CancellationToken.None));

            Assert.IsFalse(Directory.Exists(targetDir));
            CollectionAssert.AreEqual(
                stagingBefore.Order(StringComparer.Ordinal).ToArray(),
                Directory.GetDirectories(Path.GetTempPath(), "revela-package-*")
                    .Order(StringComparer.Ordinal)
                    .ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task BoundedWriteStream_WriteExceedsLimit_RejectsWithoutForwardingExcess()
    {
        await using var destination = new MemoryStream();
        await using var bounded = new BoundedWriteStream(destination, 3);

        await Assert.ThrowsExactlyAsync<InvalidDataException>(
            () => bounded.WriteAsync(new byte[4], CancellationToken.None).AsTask());

        Assert.AreEqual(0, destination.Length);
    }

    [TestMethod]
    public async Task ExtractAsync_ReturnedArchiveIdentityDoesNotMatchRequest_FailsWithoutWriting()
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var nupkg = TestPackageFactory.CreateRawPackage(
                Path.Combine(root, "wrong-identity.nupkg"),
                "Different.Plugin",
                version: "1.2.3");
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => extractor.ExtractAsync(
                    nupkg,
                    targetDir,
                    requiredPackageType: null,
                    "Expected.Plugin",
                    NuGetVersion.Parse("1.2.3"),
                    CancellationToken.None));

            Assert.IsFalse(Directory.Exists(targetDir));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ExtractAsync_CorruptLibrary_DoesNotChangeInstallation(bool hasExistingInstallation)
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-").FullName;
        try
        {
            var targetDir = Path.Combine(root, "plugins");
            var pluginDir = Path.Combine(targetDir, "Example.Plugin");
            var installedLibrary = Path.Combine(pluginDir, "Payload.dll");
            if (hasExistingInstallation)
            {
                _ = Directory.CreateDirectory(pluginDir);
                await File.WriteAllTextAsync(installedLibrary, "existing plugin");
            }

            var nupkg = TestPackageFactory.CreateRawPackage(Path.Combine(root, "corrupt.nupkg"), "Example.Plugin");
            using (var archive = await ZipFile.OpenAsync(nupkg, ZipArchiveMode.Update, CancellationToken.None))
            {
                var validEntry = archive.CreateEntry("lib/net11.0/First.dll");
                await using var stream = await validEntry.OpenAsync(CancellationToken.None);
                await stream.WriteAsync("valid"u8.ToArray());
            }

            var packageBytes = await File.ReadAllBytesAsync(nupkg);
            var payloadIndex = packageBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("payload-for-net11.0"));
            Assert.IsTrue(payloadIndex >= 0);
            packageBytes[payloadIndex] ^= 1;
            await File.WriteAllBytesAsync(nupkg, packageBytes);
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);
            var stagingBefore = Directory.GetDirectories(Path.GetTempPath(), "revela-package-*")
                .Order(StringComparer.Ordinal)
                .ToArray();

            await Assert.ThrowsExactlyAsync<InvalidDataException>(
                () => extractor.ExtractAsync(nupkg, targetDir, requiredPackageType: null, CancellationToken.None));

            Assert.IsFalse(File.Exists(Path.Combine(pluginDir, "First.dll")));
            if (hasExistingInstallation)
            {
                Assert.AreEqual("existing plugin", await File.ReadAllTextAsync(installedLibrary));
                Assert.HasCount(1, Directory.GetDirectories(targetDir));
            }
            else
            {
                Assert.IsFalse(Directory.Exists(pluginDir));
            }
            CollectionAssert.AreEqual(
                stagingBefore,
                Directory.GetDirectories(Path.GetTempPath(), "revela-package-*")
                    .Order(StringComparer.Ordinal)
                    .ToArray());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExtractAsync_InstallTargetIsReparseLink_LeavesLinkTargetUntouched(bool pointsInsidePackageRoot)
    {
        var root = Directory.CreateTempSubdirectory("revela-extract-link-").FullName;
        var targetDir = Path.Combine(root, "plugins");
        var linkPath = Path.Combine(targetDir, "Example.Plugin");
        try
        {
            Directory.CreateDirectory(targetDir);
            var linkTarget = Path.Combine(pointsInsidePackageRoot ? targetDir : root, "existing");
            Directory.CreateDirectory(linkTarget);
            try
            {
                DirectoryLinkTestHelper.Create(linkPath, linkTarget);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var existingFile = Path.Combine(linkTarget, "keep.txt");
            await File.WriteAllTextAsync(existingFile, "keeper");
            var nupkg = TestPackageFactory.CreatePackage(Path.Combine(root, "feed"), "Example.Plugin", "1.0.0");
            var extractor = new NupkgExtractor(NullLogger<NupkgExtractor>.Instance);

            var result = await extractor.ExtractAsync(nupkg, targetDir, PackageIds.PluginPackageType, CancellationToken.None);

            Assert.IsTrue(result is PackageInstallFailed);
            Assert.AreEqual("keeper", await File.ReadAllTextAsync(existingFile));
            Assert.IsFalse(File.Exists(Path.Combine(linkTarget, "Example.Plugin.dll")));
            Assert.IsFalse(File.Exists(Path.Combine(linkPath, "Example.Plugin.dll")));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(linkPath);
            Directory.Delete(root, recursive: true);
        }
    }
}
