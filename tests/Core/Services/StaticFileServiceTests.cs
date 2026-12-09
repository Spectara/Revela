using Microsoft.Extensions.Logging.Abstractions;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Sdk;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Core.Services;

[TestClass]
[TestCategory("Integration")]
public sealed class StaticFileServiceTests
{
    [TestMethod]
    public async Task CopyStaticFilesAsync_SourceContainsReparseDirectory_SkipsLinkAndCopiesSafeFiles()
    {
        var root = Directory.CreateTempSubdirectory("revela-static-copy-").FullName;
        var outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(outside);
        var sourceRoot = Path.Combine(root, "source");
        var outputRoot = Path.Combine(root, "output");
        var staticRoot = Path.Combine(sourceRoot, ProjectPaths.Static);
        Directory.CreateDirectory(staticRoot);
        await File.WriteAllTextAsync(Path.Combine(staticRoot, "safe.txt"), "hello");

        var linkedDirectory = Path.Combine(staticRoot, "linked");
        try
        {
            DirectoryLinkTestHelper.Create(linkedDirectory, outside);
        }
        catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
        {
            Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(outside, "outside.txt"), "danger");

        var service = new StaticFileService(NullLogger<StaticFileService>.Instance);

        var copied = await service.CopyStaticFilesAsync(sourceRoot, outputRoot, CancellationToken.None);

        Assert.AreEqual(1, copied);
        Assert.IsTrue(File.Exists(Path.Combine(outputRoot, "safe.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(outputRoot, "linked", "outside.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(outside, "outside.txt")));
    }

    [TestMethod]
    public async Task CopyStaticFilesAsync_OutputUnderLinkedAncestor_CopiesNestedFile()
    {
        using var project = TestProject.Create();
        var storage = Path.Combine(project.RootPath, "storage");
        Directory.CreateDirectory(storage);
        var link = Path.Combine(project.RootPath, "linked");
        try
        {
            try
            {
                DirectoryLinkTestHelper.Create(link, storage);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var staticDirectory = Path.Combine(project.SourcePath, ProjectPaths.Static, "assets");
            Directory.CreateDirectory(staticDirectory);
            await File.WriteAllTextAsync(Path.Combine(staticDirectory, "safe.txt"), "hello");
            var outputRoot = Path.Combine(link, "workspace", "published");

            var service = new StaticFileService(NullLogger<StaticFileService>.Instance);
            var copied = await service.CopyStaticFilesAsync(project.SourcePath, outputRoot, CancellationToken.None);

            Assert.AreEqual(1, copied);
            Assert.AreEqual("hello", await File.ReadAllTextAsync(Path.Combine(storage, "workspace", "published", "assets", "safe.txt")));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CopyStaticFilesAsync_OutputRootOrDescendantIsReparsePoint_ThrowsWithoutOverwriting(bool linkIsRoot)
    {
        using var project = TestProject.Create();
        var outside = Path.Combine(project.RootPath, "outside");
        Directory.CreateDirectory(outside);
        var outsideFile = Path.Combine(outside, "safe.txt");
        await File.WriteAllTextAsync(outsideFile, "keep this file");

        var staticRoot = Path.Combine(project.SourcePath, ProjectPaths.Static);
        var staticDirectory = linkIsRoot ? staticRoot : Path.Combine(staticRoot, "assets");
        Directory.CreateDirectory(staticDirectory);
        await File.WriteAllTextAsync(Path.Combine(staticDirectory, "safe.txt"), "hello");

        var outputRoot = project.OutputPath;
        var link = linkIsRoot ? outputRoot : Path.Combine(outputRoot, "assets");
        if (!linkIsRoot)
        {
            Directory.CreateDirectory(outputRoot);
        }

        try
        {
            try
            {
                DirectoryLinkTestHelper.Create(link, outside);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var service = new StaticFileService(NullLogger<StaticFileService>.Instance);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => service.CopyStaticFilesAsync(project.SourcePath, outputRoot, CancellationToken.None));

            Assert.AreEqual("keep this file", await File.ReadAllTextAsync(outsideFile));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
        }
    }

    [TestMethod]
    public async Task CopyStaticFilesAsync_CancellationRequested_ThrowsBeforeCopy()
    {
        var root = Directory.CreateTempSubdirectory("revela-static-cancel-").FullName;
        var sourceRoot = Path.Combine(root, "source");
        var outputRoot = Path.Combine(root, "output");
        var staticRoot = Path.Combine(sourceRoot, ProjectPaths.Static);
        Directory.CreateDirectory(staticRoot);
        await File.WriteAllTextAsync(Path.Combine(staticRoot, "safe.txt"), "hello");

        var service = new StaticFileService(NullLogger<StaticFileService>.Instance);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => service.CopyStaticFilesAsync(sourceRoot, outputRoot, cancellation.Token));

        Assert.IsFalse(File.Exists(Path.Combine(outputRoot, "safe.txt")));
    }
}
