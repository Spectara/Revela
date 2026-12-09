using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Models;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Packages.Commands.Packages;
using Spectara.Revela.Sdk.Services;
using Spectara.Revela.Tests.Shared.Fixtures;
using Spectre.Console;
using PackagesWizard = Spectara.Revela.Features.Packages.Commands.Revela.Wizard;
using ProjectWizard = Spectara.Revela.Commands.Project.Wizard;

namespace Spectara.Revela.Tests.Commands.Packages;

[TestClass]
[TestCategory("Unit")]
[DoNotParallelize]
public sealed class WizardTests
{
    private const string LuminaId = "Spectara.Revela.Themes.Lumina";

    private static readonly string[] ExpectedThemes = [LuminaId];
    private static readonly string[] ExpectedPlugins = ["Spectara.Revela.Plugins.Statistics", "spectara.revela.plugins.lowercase"];

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RunAsync_RemoteFeedUnreachable_OffersOnlyBundledPackagesAndPreservesCompleteIndex(bool timesOut)
    {
        var root = Directory.CreateTempSubdirectory("revela-wizard-");
        try
        {
            var bundledFeed = Path.Combine(root.FullName, "bundled");
            var customFeed = Path.Combine(root.FullName, "custom");
            _ = TestPackageFactory.CreatePackage(bundledFeed, LuminaId, "1.2.3", PackageIds.ThemePackageType);
            _ = TestPackageFactory.CreatePackage(bundledFeed, "Evil.Spectara.Revela.Plugins.Lookalike", "1.0.0");
            _ = TestPackageFactory.CreatePackage(customFeed, "Spectara.Revela.Plugins.Custom", "1.0.0");
            var sourceManager = Substitute.For<INuGetSourceManager>();
            sourceManager.GetAllSourcesWithLocationAsync(Arg.Any<CancellationToken>()).Returns([
                (new NuGetSource { Name = "bundled", Url = bundledFeed }, "bundled"),
                (NuGetSourceManager.DefaultSource, "built-in"),
                (new NuGetSource { Name = "custom", Url = customFeed }, "local")
            ]);
            var index = new PackageIndexService(TimeProvider.System, Path.Combine(root.FullName, "packages.json"));
            await index.SaveIndexAsync(new PackageIndex
            {
                LastUpdated = DateTime.UnixEpoch,
                Packages = [Entry("Spectara.Revela.Plugins.Previous")]
            });
            var previousIndex = await File.ReadAllTextAsync(index.IndexFilePath);
            using var handler = new UnreachableFeedHandler(timesOut);
            using var httpClient = new HttpClient(handler);
            var refresh = new RefreshCommand(NullLogger<RefreshCommand>.Instance, sourceManager, index, httpClient, TimeProvider.System);
            var installer = Substitute.For<IPackageInstaller>();
            installer.InstallAsync(LuminaId, PackageIds.ThemePackageType, null, bundledFeed, Arg.Any<CancellationToken>())
                .Returns(new PackageInstalled(new InstalledPackage(LuminaId, "1.2.3", [PackageIds.ThemePackageType])));
            var globalConfig = Substitute.For<IGlobalConfigManager>();
            var declarations = new PackageDeclarations(Substitute.For<IConfigService>(), globalConfig, NullLogger<PackageDeclarations>.Instance);
            var install = new PackageInstallService([installer], declarations, Path.Combine(root.FullName, "plugins"));
            var wizard = new PackagesWizard(NullLogger<PackagesWizard>.Instance, refresh, install);

            var (exitCode, output) = await ConsoleCapture.RunInteractiveAsync(() => wizard.RunAsync());

            Assert.AreEqual(PackagesWizard.ExitCodeRestartRequired, exitCode, output);
            Assert.Contains("Using only bundled packages for setup", output, StringComparison.Ordinal);
            Assert.Contains("Failed source(s): nuget.org", output, StringComparison.Ordinal);
            Assert.Contains("Install all 1 theme and 0 plugins", output, StringComparison.Ordinal);
            Assert.HasCount(1, installer.ReceivedCalls());
            _ = await installer.Received(1).InstallAsync(LuminaId, PackageIds.ThemePackageType, null, bundledFeed, Arg.Any<CancellationToken>());
            await globalConfig.Received(1).AddPackageAsync(LuminaId, "1.2.3", Arg.Any<CancellationToken>());
            Assert.AreEqual(previousIndex, await File.ReadAllTextAsync(index.IndexFilePath));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void PartitionPackages_MixedIndex_OffersOnlyOfficialPackages()
    {
        IReadOnlyList<PackageIndexEntry> packages =
        [
            Entry(LuminaId, packageType: PackageIds.ThemePackageType),
            Entry("Evil.Themes.Fake", packageType: PackageIds.ThemePackageType),
            Entry("Evil.Plugins.Core.Backdoor"),
            Entry("Evil.Spectara.Revela.Plugins.Squat"),
            Entry("Spectara.Revela.Plugins.Statistics"),
            Entry("spectara.revela.plugins.lowercase"),
        ];

        var (offeredThemes, offeredPlugins) = PackagesWizard.PartitionPackages(packages);

        CollectionAssert.AreEqual(ExpectedThemes, offeredThemes.Select(p => p.Id).ToArray());
        CollectionAssert.AreEqual(ExpectedPlugins, offeredPlugins.Select(p => p.Id).ToArray());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FormatChoiceLabel_DescriptionWithMarkup_IsRenderedLiterally(bool isTheme)
    {
        var entry = Entry(isTheme ? "Spectara.Revela.Themes.X" : "Spectara.Revela.Plugins.X", "[/][red]boom");

        var label = PackagesWizard.FormatChoiceLabel(entry, isTheme);

        Assert.Contains("[/][red]boom", Markup.Remove(label), StringComparison.Ordinal);
    }

    [TestMethod]
    public void BuildNextStepsText_UsesResolvedSourceAndOutputPaths()
    {
        var pathResolver = Substitute.For<IPathResolver>();
        var sourcePath = @"C:\temp\custom-source-folder";
        var outputPath = @"C:\temp\custom-output-folder";
        pathResolver.SourcePath.Returns(sourcePath);
        pathResolver.OutputPath.Returns(outputPath);

        var text = ProjectWizard.BuildNextStepsText(pathResolver);

        var plain = Markup.Remove(text);
        Assert.Contains(sourcePath, plain, StringComparison.Ordinal);
        Assert.Contains(outputPath, plain, StringComparison.Ordinal);
        Assert.DoesNotContain("source/", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("output/", plain, StringComparison.Ordinal);
    }

    private static PackageIndexEntry Entry(string id, string description = "Test", string packageType = PackageIds.PluginPackageType) =>
        new() { Id = id, Version = "1.0.0", Description = description, Source = "test", Types = [packageType] };

    private sealed class UnreachableFeedHandler(bool timesOut) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (timesOut)
            {
                throw new TaskCanceledException("Remote feed timed out.", new TimeoutException());
            }

            throw new HttpRequestException("Remote feed is unreachable.");
        }
    }
}
