using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Spectara.Revela.Commands;
using Spectara.Revela.Commands.Config.Site;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Hosting;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Commands.Config;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ConfigSiteCommandTests
{
    private const string ThemeName = "TestTheme";

    private const string Template = /*lang=json,strict*/ """
        { "title": "", "author": "", "description": "", "copyright": "" }
        """;

    [TestMethod]
    public async Task ExecuteAsync_EditExisting_WritesSiteJsonAndReloadsConfiguration()
    {
        using var project = TestProject.Create(p => p.WithProjectJson(new { theme = new { name = ThemeName } }));
        var sitePath = Path.Combine(project.RootPath, "site.json");
        await File.WriteAllTextAsync(sitePath, /*lang=json,strict*/ """{ "title": "Old" }""");
        using var host = BuildHost(project.RootPath);
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        Assert.AreEqual("Old", configuration["site:title"]);

        var (exitCode, _) = await RunAsync(host, "New\r");

        Assert.AreEqual(0, exitCode);
        Assert.AreEqual("New", JsonNode.Parse(await File.ReadAllTextAsync(sitePath))?["title"]?.GetValue<string>());
        Assert.AreEqual("New", configuration["site:title"], "Later steps in the same process must see the new site.json.");
        Assert.IsEmpty(Directory.GetFiles(project.RootPath, ".site.json.*.tmp"));
    }

    [TestMethod]
    public async Task ExecuteAsync_EditExisting_PreservesKeysMissingFromTemplate()
    {
        // e.g. Lumina's template has no "language"; editing must not silently drop it.
        using var project = TestProject.Create(p => p.WithProjectJson(new { theme = new { name = ThemeName } }));
        var sitePath = Path.Combine(project.RootPath, "site.json");
        await File.WriteAllTextAsync(sitePath, /*lang=json,strict*/ """
            { "title": "Old", "language": "de", "custom": { "flag": true, "list": [1, 2] } }
            """);
        using var host = BuildHost(project.RootPath);

        var (exitCode, _) = await RunAsync(host, string.Empty);

        Assert.AreEqual(0, exitCode);
        var saved = JsonNode.Parse(await File.ReadAllTextAsync(sitePath))!.AsObject();
        Assert.AreEqual("Old", saved["title"]?.GetValue<string>());
        Assert.AreEqual("de", saved["language"]?.GetValue<string>());
        Assert.IsTrue(saved["custom"]?["flag"]?.GetValue<bool>());
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse("[1, 2]"), saved["custom"]?["list"]));
        Assert.IsTrue(saved.ContainsKey("author"), "Template keys missing from the file are added.");
        Assert.AreEqual("de", host.Services.GetRequiredService<IConfiguration>()["site:language"]);
    }

    [TestMethod]
    public async Task ExecuteAsync_ThemeNotInstalled_PointsToThemeInstall()
    {
        using var project = TestProject.Create(p => p.WithProjectJson(new { theme = new { name = "Missing[Theme]" } }));
        using var host = BuildHost(project.RootPath, themeInstalled: false);

        var (exitCode, output) = await RunAsync(host, string.Empty);

        Assert.AreEqual(1, exitCode);
        Assert.Contains("revela theme install Missing[Theme]", output);
        Assert.DoesNotContain("plugin install", output);
    }

    [TestMethod]
    public async Task ExecuteAsync_NonInteractiveConsole_FailsWithoutPromptingOrWriting()
    {
        using var project = TestProject.Create(p => p.WithProjectJson(new { theme = new { name = ThemeName } }));
        var sitePath = Path.Combine(project.RootPath, "site.json");
        using var host = BuildHost(project.RootPath, interactive: false);

        var (exitCode, output) = await RunAsync(host, string.Empty);

        Assert.AreEqual(1, exitCode);
        Assert.Contains("interactive", output, StringComparison.OrdinalIgnoreCase);
        Assert.IsFalse(File.Exists(sitePath));
    }

    private static IHost BuildHost(string projectRoot, bool interactive = true, bool themeInstalled = true)
    {
        var theme = Substitute.For<ITheme>();
        theme.Metadata.Returns(new PackageMetadata
        {
            Id = "Test.Themes." + ThemeName,
            Name = ThemeName,
            Version = "1.0.0",
            Description = "Test theme",
        });
        theme.GetSiteTemplate().Returns(_ => new MemoryStream(Encoding.UTF8.GetBytes(Template)));
        var registry = Substitute.For<IThemeRegistry>();
        registry.GetAvailableThemes(Arg.Any<string>()).Returns(themeInstalled ? [theme] : []);
        var capabilities = Substitute.For<IConsoleCapabilities>();
        capabilities.IsInteractive.Returns(interactive);

        return RevelaTestHost.Build(projectRoot, services =>
        {
            services.AddRevelaCommands();
            services.AddSingleton(registry);
            services.AddSingleton(capabilities);
        });
    }

    private static Task<(int ExitCode, string Output)> RunAsync(IHost host, string input) =>
        ConsoleCapture.RunInteractiveAsync(
            () => host.Services.GetRequiredService<ConfigSiteCommand>().ExecuteAsync(CancellationToken.None),
            input);
}
