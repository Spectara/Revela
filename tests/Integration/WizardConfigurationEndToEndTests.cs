using System.CommandLine;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Spectara.Revela.Commands;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Features.Generate.Abstractions;
using Spectara.Revela.Features.Generate.Models.Results;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Hosting;
using Spectara.Revela.Tests.Shared.Fixtures;
using Spectara.Revela.Themes.Lumina;
using ProjectWizard = Spectara.Revela.Commands.Project.Wizard;

namespace Spectara.Revela.Tests.Integration;

[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class WizardConfigurationEndToEndTests
{
    [TestMethod]
    public async Task ThemeAndImagesSteps_DefaultTheme_PersistAndComplete()
    {
        using var project = TestProject.Create(builder => builder
            .WithProjectJson(new { project = new { name = "Setup" } }));
        using var host = RevelaTestHost.Build(project.RootPath, services =>
        {
            services.AddRevelaCommands();
            services.AddSingleton<ITheme>(new LuminaTheme());
            services.AddSingleton<IPackageContext, EmptyPackageContext>();
            services.AddSingleton<IConsoleCapabilities>(new FakeConsoleCapabilities(isInteractive: true));
        });
        var steps = host.Services.GetServices<IWizardStep>().ToList();
        var themeStep = steps.Single(step => step.Name == "Select Theme");
        var imagesStep = steps.Single(step => step.Name == "Image Settings");

        var (themeExit, _) = await ConsoleCapture.RunInteractiveAsync(() => themeStep.ExecuteAsync(CancellationToken.None));

        Assert.AreEqual(0, themeExit);
        using (var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(project.RootPath, "project.json"))))
        {
            Assert.AreEqual("Lumina", document.RootElement.GetProperty("theme").GetProperty("name").GetString());
        }

        var (imagesExit, output) = await ConsoleCapture.RunInteractiveAsync(() => imagesStep.ExecuteAsync(CancellationToken.None));

        Assert.AreEqual(0, imagesExit, output);
        using var updated = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(project.RootPath, "project.json")));
        var images = updated.RootElement.GetProperty("generate").GetProperty("images");
        Assert.IsTrue(images.EnumerateObject().Any(format => format.Value.GetInt32() > 0));
        Assert.AreEqual("Lumina", updated.RootElement.GetProperty("theme").GetProperty("name").GetString());
    }

    [TestMethod]
    public async Task RunAsync_DefaultProjectSetup_CompletesAndGeneratesSite()
    {
        using var project = TestProject.Create(builder => builder
            .WithProjectJson(new { project = new { name = "Temporary" } })
            .AddGallery("Photos", gallery => gallery.AddRealImage("one.jpg", 800, 600)));
        File.Delete(project.ProjectJsonPath);

        using var host = RevelaTestHost.Build(project.RootPath, services =>
        {
            services.AddRevelaCommands();
            services.AddSingleton<ITheme>(new LuminaTheme());
            services.AddSingleton<IPackageContext, EmptyPackageContext>();
            services.AddSingleton<IConsoleCapabilities>(new FakeConsoleCapabilities(isInteractive: true));
        });

        var wizard = host.Services.GetRequiredService<ProjectWizard>();
        var (exitCode, output) = await ConsoleCapture.RunInteractiveAsync(
            () => wizard.RunAsync(CancellationToken.None));

        Assert.AreEqual(0, exitCode, output);
        Assert.Contains("Project Settings", output, StringComparison.Ordinal);
        Assert.Contains("Directory Paths", output, StringComparison.Ordinal);
        Assert.Contains("Select Theme", output, StringComparison.Ordinal);
        Assert.Contains("Image Settings", output, StringComparison.Ordinal);
        Assert.Contains("Site Metadata", output, StringComparison.Ordinal);
        Assert.Contains("Project created successfully", output, StringComparison.Ordinal);
        Assert.DoesNotContain("No Theme Selected", output, StringComparison.OrdinalIgnoreCase);
        Assert.IsTrue(File.Exists(project.ProjectJsonPath));
        Assert.IsTrue(File.Exists(Path.Combine(project.RootPath, "site.json")));

        using (var projectConfig = JsonDocument.Parse(await File.ReadAllTextAsync(project.ProjectJsonPath)))
        {
            Assert.AreEqual(
                "Lumina",
                projectConfig.RootElement.GetProperty("theme").GetProperty("name").GetString());
            Assert.IsTrue(
                projectConfig.RootElement.GetProperty("generate").GetProperty("images")
                    .EnumerateObject().Any(format => format.Value.GetInt32() > 0));
        }

        using (var siteConfig = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(project.RootPath, "site.json"))))
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(siteConfig.RootElement.GetProperty("title").GetString()));
        }

        var content = await host.Services.GetRequiredService<IContentService>()
            .ScanAsync(cancellationToken: CancellationToken.None);
        Assert.IsTrue(content.Success, content.ErrorMessage);
        var pages = await host.Services.GetRequiredService<IRenderService>()
            .RenderAsync(cancellationToken: CancellationToken.None);
        Assert.IsTrue(pages.Success, pages.ErrorMessage);
        var images = await host.Services.GetRequiredService<IImageService>()
            .ProcessAsync(new ProcessImagesOptions(), cancellationToken: CancellationToken.None);
        Assert.IsTrue(images.Success, images.ErrorMessage);
        Assert.IsTrue(File.Exists(Path.Combine(project.OutputPath, "index.html")));
        Assert.IsTrue(File.Exists(Path.Combine(project.OutputPath, "photos", "index.html")));
    }

    private sealed class EmptyPackageContext : IPackageContext
    {
        public IReadOnlyList<LoadedPluginInfo> Plugins => [];

        public IReadOnlyList<LoadedThemeInfo> Themes => [];

        public void RegisterCommands(RootCommand rootCommand, IServiceProvider services, CommandRegisteredCallback? onCommandRegistered = null)
        {
        }
    }
}
