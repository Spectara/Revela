using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Spectara.Revela.Commands;
using Spectara.Revela.Features.Generate;
using Spectara.Revela.Features.Generate.Abstractions;
using Spectara.Revela.Features.Generate.Infrastructure;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Tests.Shared.Fixtures;
using Spectara.Revela.Themes.Lumina;

namespace Spectara.Revela.Tests.Integration;

/// <summary>
/// Renders the checked-in revela.website sample with its Lumina overrides.
/// </summary>
[TestClass]
[TestCategory("E2E")]
public sealed partial class WebsiteThemeEndToEndTests
{
    [TestMethod]
    public async Task RenderAsync_CheckedInWebsiteInput_RendersEveryPageAndThemeStructure()
    {
        var website = await RenderWebsiteAsync();

        Assert.HasCount(
            website.ExpectedPages.Count,
            website.Pages.Keys.Where(IsIndexPage),
            "Every non-container checked-in _index.revela file must produce one HTML page.");
        foreach (var expectedPage in website.ExpectedPages)
        {
            Assert.IsTrue(
                website.Pages.TryGetValue(expectedPage, out var html),
                $"Checked-in sample page '{expectedPage}' was not rendered.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(html), expectedPage);
        }

        foreach (var (page, html) in website.Pages)
        {
            HeadingOrderAssert.Sequential(page, html);
        }

        var guidePage = Sidebar(website.Pages["docs/guide/source-structure/index.html"]);
        Assert.Contains("<summary>Docs menu</summary>", guidePage);
        Assert.Contains("<nav aria-label=\"Docs\">", guidePage);
        Assert.Contains("<span>Guide</span>", guidePage);
        Assert.Contains(">Static Files</a>", guidePage);
        Assert.Contains("aria-current=\"page\">Source Structure</a>", guidePage);

        var staticFiles = Sidebar(
            website.Pages["docs/guide/source-structure/static-files/index.html"]);
        Assert.Contains("aria-current=\"page\">Static Files</a>", staticFiles);
        Assert.AreEqual(1, AriaCurrentPattern().Count(staticFiles), "Only the current page is marked.");
        Assert.Contains("<span>Guide</span>", staticFiles);
        Assert.Contains(">Source Structure</a>", staticFiles);
        Assert.Contains(">Creating Pages</a>", staticFiles);
        Assert.Contains(">CLI Reference</a>", staticFiles);

        var home = website.Pages["index.html"];
        Assert.Contains("Reveal what <em>you</em> see.", home);
        Assert.Contains("<h1>Revela</h1>", home);
        Assert.Contains("<article>", home);

        var docs = website.Pages["docs/get-started/first-site/index.html"];
        Assert.Contains("_assets/prism.js", docs);
        Assert.Contains("_assets/website.css", docs);

        var faq = website.Pages["pages/faq/index.html"];
        Assert.Contains("<article>", faq);
        Assert.DoesNotContain("_assets/prism.js", faq);

        Assert.Contains("CNAME", website.OutputFiles);
        Assert.Contains("robots.txt", website.OutputFiles);
        Assert.Contains("favicon/site.webmanifest", website.OutputFiles);
        Assert.Contains("_assets/website.css", website.OutputFiles);
        Assert.Contains("_assets/prism.js", website.OutputFiles);
        Assert.Contains("404.html", website.Pages.Keys);
    }

    private static string Sidebar(string html)
    {
        var start = html.IndexOf("<aside>", StringComparison.Ordinal);
        var end = html.IndexOf("</aside>", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, "The docs page needs a sidebar.");
        return html[start..end];
    }

    private static async Task<RenderedWebsite> RenderWebsiteAsync()
    {
        var sampleRoot = FindSampleRoot();
        using var project = TestProject.Create();

        CopyDirectory(Path.Combine(sampleRoot, "source"), project.SourcePath);
        CopyFile(
            Path.Combine(sampleRoot, "project.json"),
            project.ProjectJsonPath);
        CopyFile(
            Path.Combine(sampleRoot, "site.json"),
            Path.Combine(project.RootPath, "site.json"));

        var themeTarget = Path.Combine(project.RootPath, ProjectPaths.Themes, "Lumina");
        CopyDirectory(Path.Combine(sampleRoot, "themes", "Lumina"), themeTarget);

        using var host = RevelaTestHost.Build(project.RootPath, services =>
        {
            services.AddRevelaCommands();
            services.AddGenerateFeature();
            services.AddSingleton<ITheme>(new LuminaTheme());
        });
        var scan = await host.Services.GetRequiredService<IContentService>().ScanAsync();
        var render = await host.Services.GetRequiredService<IRenderService>().RenderAsync();

        Assert.IsTrue(scan.Success, scan.ErrorMessage);
        Assert.IsTrue(render.Success, render.ErrorMessage);
        var pages = Directory.GetFiles(project.OutputPath, "*.html", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(project.OutputPath, path).Replace('\\', '/'),
                File.ReadAllText,
                StringComparer.Ordinal);
        var outputFiles = Directory.GetFiles(
                project.OutputPath,
                "*",
                SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(project.OutputPath, path).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        return new RenderedWebsite(pages, ExpectedPages(sampleRoot), outputFiles);
    }

    private static string FindSampleRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "revela-website");
            if (File.Exists(Path.Combine(candidate, "project.json")))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            "Could not locate samples/revela-website above the test output directory.");
    }

    private static IReadOnlyList<string> ExpectedPages(string sampleRoot)
    {
        var sourceRoot = Path.Combine(sampleRoot, "source");
        return
        [
            .. Directory
                .EnumerateFiles(sourceRoot, "_index.revela", SearchOption.AllDirectories)
                .Where(path => !ContainerPattern().IsMatch(File.ReadAllText(path)))
                .Select(path => ExpectedPagePath(sourceRoot, path))
                .OrderBy(path => path, StringComparer.Ordinal)
        ];
    }

    private static string ExpectedPagePath(string sourceRoot, string indexPath)
    {
        var relativeDirectory = Path.GetRelativePath(
            sourceRoot,
            Path.GetDirectoryName(indexPath)!);
        if (relativeDirectory == ".")
        {
            return "index.html";
        }

        var slug = string.Join(
            '/',
            relativeDirectory
                .Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(SampleSlug));
        return $"{slug}/index.html";
    }

    private static string SampleSlug(string segment) => UrlBuilder.ToSlug(segment);

    private static bool IsIndexPage(string path) =>
        path.Equals("index.html", StringComparison.Ordinal)
        || path.EndsWith("/index.html", StringComparison.Ordinal);

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            CopyFile(
                file,
                Path.Combine(target, Path.GetRelativePath(source, file)));
        }
    }

    private static void CopyFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    [GeneratedRegex("aria-current=\"page\"")]
    private static partial Regex AriaCurrentPattern();

    [GeneratedRegex(
        @"^\s*container\s*=\s*true\s*$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ContainerPattern();

    private sealed record RenderedWebsite(
        IReadOnlyDictionary<string, string> Pages,
        IReadOnlyList<string> ExpectedPages,
        IReadOnlySet<string> OutputFiles);
}
