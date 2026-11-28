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
    public async Task CopyStaticFilesAsync_OutputRootIsReparsePoint_ThrowsWithoutWriting()
    {
        var root = Directory.CreateTempSubdirectory("revela-static-output-").FullName;
        var outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(outside);
        var sourceRoot = Path.Combine(root, "source");
        var outputRoot = Path.Combine(root, "linked-output");

        var staticRoot = Path.Combine(sourceRoot, ProjectPaths.Static);
        Directory.CreateDirectory(staticRoot);
        await File.WriteAllTextAsync(Path.Combine(staticRoot, "safe.txt"), "hello");

        try
        {
            DirectoryLinkTestHelper.Create(outputRoot, outside);
        }
        catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
        {
            Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
            return;
        }

        var service = new StaticFileService(NullLogger<StaticFileService>.Instance);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => service.CopyStaticFilesAsync(sourceRoot, outputRoot, CancellationToken.None));

        Assert.IsFalse(File.Exists(Path.Combine(outside, "safe.txt")));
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
