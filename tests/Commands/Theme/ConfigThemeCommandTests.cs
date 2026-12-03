using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Theme.Commands;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Models;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Commands.Theme;

[TestClass]
[TestCategory("Unit")]
[DoNotParallelize]
public sealed class ConfigThemeCommandTests
{
    [TestMethod]
    public async Task ExecuteAsync_NoOptionsNonInteractive_FailsWithHintWithoutUpdate()
    {
        var (command, themeService) = CreateCommand();

        var (exitCode, output) = await ConsoleCapture.RunAsync(
            () => command.ExecuteAsync(null, null, clearViewer: false, CancellationToken.None));

        Assert.AreEqual(1, exitCode);
        Assert.Contains("revela config theme --set <theme>", output);
        await themeService.DidNotReceive().UpdateAsync(
            Arg.Any<ThemeUpdateRequest>(),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExecuteAsync_ThemeOptionNonInteractive_UpdatesWithoutPrompting()
    {
        var (command, themeService) = CreateCommand();

        var (exitCode, _) = await ConsoleCapture.RunAsync(
            () => command.ExecuteAsync("Full", null, clearViewer: false, CancellationToken.None));

        Assert.AreEqual(0, exitCode);
        await themeService.Received(1).UpdateAsync(Arg.Any<ThemeUpdateRequest>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExecuteAsync_ViewerWithoutTheme_UpdatesCurrentThemeViewerOnly()
    {
        var (command, themeService) = CreateCommand();

        var exitCode = await command.ExecuteAsync(null, "lightbox", clearViewer: false, CancellationToken.None);

        Assert.AreEqual(0, exitCode);
        await themeService.Received(1).UpdateAsync(
            Arg.Is<ThemeUpdateRequest>(request => request.ThemeName == null
                && request.PhotoViewer == PhotoViewerMode.Lightbox
                && !request.ClearPhotoViewer),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExecuteAsync_SameThemeWithViewer_ProcessesViewerUpdate()
    {
        var (command, themeService) = CreateCommand();

        var exitCode = await command.ExecuteAsync("Full", "page", clearViewer: false, CancellationToken.None);

        Assert.AreEqual(0, exitCode);
        await themeService.Received(1).UpdateAsync(
            Arg.Is<ThemeUpdateRequest>(request => request.ThemeName == "Full"
                && request.PhotoViewer == PhotoViewerMode.Page),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExecuteAsync_ViewerWithStaleCurrentTheme_ReturnsErrorWithoutUpdate()
    {
        var (command, themeService) = CreateCommand(currentThemeName: "Missing");

        var exitCode = await command.ExecuteAsync(null, "lightbox", clearViewer: false, CancellationToken.None);

        Assert.AreEqual(1, exitCode);
        await themeService.DidNotReceive().UpdateAsync(
            Arg.Any<ThemeUpdateRequest>(),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task ExecuteAsync_PromptKeepsCurrentTheme_WritesThemeName()
    {
        // The setup wizard prompts; accepting the preselected default must still record it in project.json.
        var (command, themeService) = CreateCommand(currentThemeName: "Lumina", installedThemeName: "Lumina", interactive: true);

        var (exitCode, _) = await ConsoleCapture.RunInteractiveAsync(
            () => command.ExecuteAsync(null, CancellationToken.None));

        Assert.AreEqual(0, exitCode);
        await themeService.Received(1).UpdateAsync(
            Arg.Is<ThemeUpdateRequest>(request => request.ThemeName == "Lumina"),
            Arg.Any<CancellationToken>());
    }

    private static (ConfigThemeCommand Command, IThemeService ThemeService) CreateCommand(
        string currentThemeName = "Full",
        string installedThemeName = "Full",
        bool interactive = false)
    {
        var configService = Substitute.For<IConfigService>();
        configService.IsProjectInitialized().Returns(true);

        var capabilities = new PhotoViewerCapabilities
        {
            Supported = [PhotoViewerMode.Page, PhotoViewerMode.Lightbox, PhotoViewerMode.None],
            Default = PhotoViewerMode.Page
        };
        var metadata = new PackageMetadata
        {
            Id = $"Spectara.Revela.Themes.{installedThemeName}",
            Name = installedThemeName,
            Version = "1.0.0",
            Description = "Test theme"
        };
        var themeService = Substitute.For<IThemeService>();
        themeService.GetCurrentTheme().Returns(new ThemeInfoResult
        {
            ThemeName = currentThemeName,
            Source = "local",
            PhotoViewerCapabilities = capabilities
        });
        themeService.ListAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new ThemeListResult
        {
            Installed =
            [
                new ThemeInfo
                {
                    Metadata = metadata,
                    IsLocal = true,
                    PhotoViewerCapabilities = capabilities
                }
            ]
        });
        themeService.UpdateAsync(Arg.Any<ThemeUpdateRequest>(), Arg.Any<CancellationToken>()).Returns(
            callInfo => new ThemeUpdateResult
            {
                Success = true,
                ThemeName = callInfo.ArgAt<ThemeUpdateRequest>(0).ThemeName ?? installedThemeName
            });

        return (new ConfigThemeCommand(
            NullLogger<ConfigThemeCommand>.Instance,
            configService,
            themeService,
            interactive ? new FakeConsoleCapabilities(isInteractive: true) : FakeConsoleCapabilities.NonInteractive), themeService);
    }
}
