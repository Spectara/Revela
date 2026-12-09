# Revela Sample Sites

The samples are real Revela projects used as documentation fixtures,
integration-test inputs and manual smoke tests.

## Samples

| Sample | Purpose | PR verification |
|--------|---------|-----------------|
| [`showcase/`](showcase/) | Filter galleries, shared `_images/`, EXIF, statistics and photo viewer modes | Generated and checked |
| [`calendar/`](calendar/) | Local iCalendar input plus Calendar plugin page templates | Generated and checked |
| [`revela-website/`](revela-website/) | Product website, documentation navigation and Lumina theme overrides | Generated and checked |
| [`onedrive/`](onedrive/) | Download a shared OneDrive folder and generate a site from it | Not run in PR CI; opt-in release check |

`showcase` and `revela-website` contain the images needed for deterministic local
generation. The website's optional homepage photo strip is ignored and is synced
during deployment. The OneDrive sample's downloaded source is ignored by Git
and requires a real sync.

## Generate a Sample From the Repository

Use `Cli.Embedded` for repository samples. It links the built-in plugins and
themes needed by the examples:

```powershell
Push-Location samples/showcase
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

For individual pipeline steps:

```powershell
Push-Location samples/showcase
dotnet run --project ../../src/Cli.Embedded -- generate scan
dotnet run --project ../../src/Cli.Embedded -- generate images
dotnet run --project ../../src/Cli.Embedded -- generate pages
Pop-Location
```

Run commands from the sample directory because Revela treats the current folder
as the project. Use `samples/revela-website` or `samples/calendar` in place of
`samples/showcase` for those examples. OneDrive additionally requires:

```powershell
Push-Location samples/onedrive
dotnet run --project ../../src/Cli.Embedded -- source onedrive sync
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

## Sample Conventions

Every page is described by `_index.revela`, with TOML front matter delimited by
`+++`:

```toml
+++
title = "About"
description = "About this portfolio"
template = "page"
+++

Write the page body in Markdown below the closing delimiter.
```

Generated `output/`, `.revela/` build data and the OneDrive-only downloaded source
are not committed. Sample-specific exceptions are documented in the sample
README or `.gitignore`.

## Verification

The PR workflow builds `Cli.Embedded` once, generates fresh temporary copies of
the three Git-tracked sites and verifies:

- every non-container `_index.revela` has a non-empty HTML page;
- local links, `srcset` image references and CSS `url(...)` targets resolve;
- generated theme assets and expected image variants exist;
- the website output contains the expected `CNAME` and `.nojekyll`.

Run the same check after building `Cli.Embedded` in Release:

```powershell
.\scripts\verify-samples.ps1 -Configuration Release
```

The script uses temporary copies, so it does not modify checked-in samples.

For the OneDrive sample, run
[`test-release.ps1 -IncludeOneDrive`](../docs/development.md#test-a-local-build).
It syncs the real share into a fresh project and checks the generated site.

## Integration Tests

Tests use MSTest v4, not xUnit or NUnit. Synthetic projects use the real
filesystem fixtures:

```csharp
using var project = TestProject.Create(p => p
    .WithProjectJson(new
    {
        project = new { name = "Sample Test" },
        theme = new { name = "Lumina" }
    })
    .AddGallery("Landscapes", gallery => gallery
        .WithMarkdown("# Landscapes")
        .AddRealImage("sunset.jpg", 1920, 1080)));

using var host = RevelaTestHost.Build(project.RootPath, services =>
{
    services.AddRevelaCommands();
    services.AddGenerateFeature();
    services.AddSingleton<ITheme>(new LuminaTheme());
});

var scan = await host.Services.GetRequiredService<IContentService>().ScanAsync();
Assert.IsTrue(scan.Success, scan.ErrorMessage);
```

For an example that renders the checked-in website rather than synthetic content,
see [`WebsiteThemeEndToEndTests`](../tests/Integration/WebsiteThemeEndToEndTests.cs).
