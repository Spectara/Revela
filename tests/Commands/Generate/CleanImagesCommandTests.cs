using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Generate.Commands;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Configuration;
using Spectara.Revela.Sdk.Models.Manifest;
using Spectara.Revela.Sdk.Services;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Commands.Generate;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class CleanImagesCommandTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ExecuteAsync_ThemeAndManifestSizes_KeepValidVariantsAndRemoveUnused(bool viaCli)
    {
        using var project = TestProject.Create();
        var imageDirectory = Path.Combine(project.OutputPath, "images", "photos", "one");
        Directory.CreateDirectory(imageDirectory);
        foreach (var name in new[] { "320.jpg", "640.jpg", "960.jpg", "640.webp" })
        {
            await File.WriteAllTextAsync(Path.Combine(imageDirectory, name), "image");
        }

        var sizes = Substitute.For<IImageSizesProvider>();
        sizes.GetSizes().Returns([320]);
        var command = CreateCommand(project, sizes, jpgQuality: 85);

        var success = viaCli
            ? (await ConsoleCapture.RunAsync(() => command.ExecuteAsync(CancellationToken.None))).ExitCode == 0
            : (await ((IPipelineStep)command).ExecuteAsync()).Success;

        Assert.IsTrue(success);
        Assert.IsTrue(File.Exists(Path.Combine(imageDirectory, "320.jpg")), "Theme size must be preserved.");
        Assert.IsTrue(File.Exists(Path.Combine(imageDirectory, "640.jpg")), "Per-image size must be preserved.");
        Assert.IsFalse(File.Exists(Path.Combine(imageDirectory, "960.jpg")), "Unused size must be removed.");
        Assert.IsFalse(File.Exists(Path.Combine(imageDirectory, "640.webp")), "Disabled format must be removed.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ExecuteAsync_ThemeSizesUnavailable_FailsAndPreservesFiles(bool viaCli)
    {
        using var project = TestProject.Create();
        var imageDirectory = Path.Combine(project.OutputPath, "images", "photos", "one");
        Directory.CreateDirectory(imageDirectory);
        var imageFile = Path.Combine(imageDirectory, "960.jpg");
        await File.WriteAllTextAsync(imageFile, "image");
        var sizes = Substitute.For<IImageSizesProvider>();
        sizes.GetSizes().Returns(_ => throw new InvalidOperationException("Theme sizes unavailable"));
        var command = CreateCommand(project, sizes, jpgQuality: 85);

        if (viaCli)
        {
            var (exitCode, output) = await ConsoleCapture.RunAsync(() => command.ExecuteAsync(CancellationToken.None));
            Assert.AreEqual(1, exitCode);
            Assert.Contains("Theme sizes unavailable", output, StringComparison.Ordinal);
        }
        else
        {
            var result = await ((IPipelineStep)command).ExecuteAsync();
            Assert.IsFalse(result.Success);
            Assert.IsNotNull(result.ErrorMessage);
            Assert.Contains("Theme sizes unavailable", result.ErrorMessage, StringComparison.Ordinal);
        }

        Assert.IsTrue(File.Exists(imageFile));
    }

    [TestMethod]
    public async Task ExecuteAsync_NoFormats_ReportsConfigurationBeforeResolvingTheme()
    {
        using var project = TestProject.Create();
        Directory.CreateDirectory(Path.Combine(project.OutputPath, "images"));
        var sizes = Substitute.For<IImageSizesProvider>();
        sizes.GetSizes().Returns(_ => throw new InvalidOperationException("Theme sizes unavailable"));
        var command = CreateCommand(project, sizes, jpgQuality: 0);

        var (exitCode, output) = await ConsoleCapture.RunAsync(() => command.ExecuteAsync(CancellationToken.None));

        Assert.AreEqual(1, exitCode);
        Assert.Contains("No image formats configured", output, StringComparison.Ordinal);
        sizes.DidNotReceive().GetSizes();
    }

    private static CleanImagesCommand CreateCommand(TestProject project, IImageSizesProvider sizes, int jpgQuality)
    {
        var paths = Substitute.For<IPathResolver>();
        paths.SourcePath.Returns(project.SourcePath);
        paths.OutputPath.Returns(project.OutputPath);
        var manifest = Substitute.For<IManifestRepository>();
        manifest.Images.Returns(new Dictionary<string, ImageContent>
        {
            ["photos/one.jpg"] = new ImageContent
            {
                Filename = "one.jpg",
                Width = 640,
                Height = 480,
                Sizes = [640]
            }
        });
        var generate = Substitute.For<IOptionsMonitor<GenerateConfig>>();
        generate.CurrentValue.Returns(new GenerateConfig { Images = new ImageConfig { Jpg = jpgQuality } });

        return new CleanImagesCommand(
            NullLogger<CleanImagesCommand>.Instance,
            paths,
            manifest,
            sizes,
            generate,
            Options.Create(new ProjectEnvironment { Path = project.RootPath }));
    }
}
