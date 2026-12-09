# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.0.1-beta.24] - 2026-12-09

### Changed

- **.NET 11 and C# 15** - Revela now targets .NET 11. The .NET tool and plugin development require the .NET 11 SDK; self-contained downloads still require no .NET installation. .NET 11 raises the minimum x64 CPU requirement to x86-64-v2 and requires LSE on Windows ARM64.
- **Plugin package compatibility** - Installs select the nearest compatible target framework.
- **Lower memory use when compressing large sites** - `generate compress` streams files instead of buffering them in full and caps the combined input and output buffers across workers. Unchanged files still keep their existing gzip and Brotli sidecars.
- **Sample and release verification** - CI checks the three Git-tracked samples. Website deployment rejects unresolved download placeholders and missing responsive image variants before publishing. The separate OneDrive release check syncs the real share and verifies the resulting site. SDK package-consumer checks retain their logs without treating expected compiler errors as CI failures.

### Removed

- **Unused `theme.images` configuration** - Set image sizes in the theme's `Configuration/images.json` or in a project theme override. `theme.images` in `project.json` did not control the generated sizes.
- **Image processing benchmarks** - Removed the BenchmarkDotNet suite; its results were no longer sufficiently representative to guide decisions.

### Fixed

- **Project setup remembers the chosen theme** - The setup wizard saves the selection in `project.json`. Missing or blank paths, theme names, site language and sorting values now use the same defaults across setup, generation and configuration commands.
- **Setup can use bundled packages offline** - If remote feeds cannot be scanned, the setup wizard can install the included themes and plugins without replacing the last complete package index.
- **Generation keeps the theme's 404 when an override is skipped** - A linked static override that cannot be published no longer suppresses the theme's 404 page.
- **Projects stored under linked parent directories** - Static file copying and package installation accept a regular destination under a linked ancestor, but still refuse links at or inside the destination root.
- **Image cleanup keeps valid sizes** - `clean images` uses the active theme's sizes and the scan manifest. If it cannot load the theme sizes, it reports the error and leaves existing files alone.
- **Site generation** - Image processing responds to cancellation, and overlapping filtered galleries keep their own photo links and navigation context.
- **Calendar failures preserve the last good data** - Failed downloads no longer replace the local calendar file, and invalid or missing calendar input leaves the last generated JSON intact.
- **Local preview shuts down cleanly** - `serve` limits concurrent requests and cancels active transfers on shutdown so they release their open files.
- **SDK template models** - The source generator escapes identifiers that would otherwise produce invalid C#.

### Security

- **Safer package feeds and installs** - Package identities and archives are checked before existing files are overwritten. Feed requests reject untrusted destinations, and feed diagnostics omit credentials.
- **Project file boundaries** - Site generation, static file copying, cleanup and the local preview reject linked paths that would bypass their configured file boundaries.
- **Calendar and OneDrive sources** - Calendar downloads check redirect destinations. OneDrive command diagnostics no longer expose sensitive share URLs.

### Dependencies

- **Runtime dependencies** - Updated Microsoft.Extensions to 11.0.1, HTTP resilience to 11.1.0, System.CommandLine to 3.0.1, NuGet client libraries to 8.0.1, Scriban to 7.6.1, Markdig to 1.6.0 and NetVips.Native to 8.18.8.

## [0.0.1-beta.23] - 2026-10-27

### Changed

- **Docs separate everyday customization from theme authoring** - "Theme Customization" on revela.website now covers only what site owners change without template code (footer text, colors, fonts, language, overrides). Required partials, image helpers, template editing, UI text files, image sizes and theme extensions moved to a new **Theme Authoring** page in the developer section. The docs start page points developers straight to their section. A first, small step for #86; no other URLs changed.
- **revela.website scrollbars match the theme** - the page, the docs sidebar and code blocks scroll with an accent-colored thumb on a transparent track (CSS `scrollbar-color`), slim inside the sidebar and code blocks. Photo pages keep Lumina's own look.
- **Updated dependencies** - Microsoft.Extensions packages to 10.0.14, Microsoft.Extensions.Http.Resilience to 10.11.0, System.CommandLine to 2.0.14, Markdig to 1.5.0, MSTest and MSTest.Analyzers to 4.5.2, and Microsoft.SourceLink.GitHub to 10.0.402.

### Security

- **Scriban 7.5.3** - includes fixes for template-triggered resource exhaustion ([GHSA-95w2-9mjq-6c74](https://github.com/scriban/scriban/security/advisories/GHSA-95w2-9mjq-6c74)) and additional runtime hardening. Revela continues to treat templates as trusted input, not as sandboxed code.
- **Patched package-signature dependency** - pin the transitive System.Security.Cryptography.Pkcs dependency to 10.0.13 instead of the vulnerable 8.0.1 pulled in by NuGet.Packaging ([GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx), [GHSA-2fmv-rv2c-59x7](https://github.com/advisories/GHSA-2fmv-rv2c-59x7)).
- **Patched runtime in self-contained releases** - builds now use .NET SDK 10.0.403 with .NET 10.0.14, including the [out-of-band runtime security fixes](https://github.com/dotnet/core/blob/main/release-notes/10.0/10.0.14/10.0.14.md). Updating an installed .NET runtime does not update older self-contained Revela downloads; replace those downloads to receive the fixes.

## [0.0.1-beta.22] - 2026-10-06

### Added

- **Wide-gamut photos in Display P3** - photos whose colours sRGB cannot show (a sunset, flowers or neon exported in Display P3 or Adobe RGB) are now published in Display P3 with the 480-byte profile embedded, in AVIF, WebP and JPG alike. iPhones, iPads, Macs, flagship Android phones and wide-gamut monitors show the full colours; other screens convert the profile and show the photo as before, without a colour cast. Every other photo is published exactly as before (untagged sRGB, byte-identical). The scan decides per photo from its small preview: at least 0.1 % of it must differ by more than ΔE00 3 from the nearest sRGB colour, so a Display P3 or Adobe RGB profile alone is not enough — in-gamut photos with such profiles stay sRGB, even with JPEG noise just outside sRGB. Photos with an sRGB profile are recognised by their profile, so the scan is as fast as before (1,201 photos: no measurable difference, none detected as P3). Adobe RGB and ProPhoto photos with wider colours are converted to Display P3 (perceptual). `generate.images.wideGamut: false` publishes every photo in sRGB; switching it re-encodes only the wide-gamut photos. Because social networks often drop colour profiles, each P3 photo also gets one untagged sRGB JPEG (`<size>.srgb.jpg`, the largest size up to 1920 px) that Lumina's `og:image` uses. Templates read the variants' colour space as `image.gamut` (`"p3"` or `"srgb"`); the placeholder `image.color` stays sRGB. The manifest records the detected gamut, so the next scan re-reads metadata once; sRGB photos are not re-encoded. HDR gain maps are still published as standard dynamic range.
- **Plugins can only read and write their own settings** - a plugin or theme now reads and writes only its own `plugins:<key>` node. This is enforced, not just a convention. At compile time, every project with `PackageType` `RevelaPlugin` or `RevelaTheme` (in this repository and via the SDK package) gets:
  - **REVELA003** (new SDK analyzer): `BindConfiguration` may only bind a `[RevelaConfig]` type of the same assembly, and only to that type's constant section.
  - **The configuration APIs are banned** via BannedApiAnalyzers (`RS0030`): `IConfiguration` & co., `ConfigurationBinder`, `Configure<T>(IConfiguration)` and `OptionsBuilder.Bind`.
  - **All of them, plus REVELA001/002, are errors**, even without `TreatWarningsAsErrors` and regardless of `.editorconfig` severity settings.

  Code generated by the configuration binding generator for an allowed `BindConfiguration` is exempt from the ban. At runtime, the new `IPluginSettingsWriter<T>` is the only way a plugin persists settings; it writes below `T`'s own section in `project.json` and throws unless the plugin that declares `T` owns that key. The Serve, Statistics and OneDrive config commands use it. See [plugin configuration isolation](docs/security-model.md#plugin-configuration-isolation); a plugin is still in-process code, so this guards against mistakes, not against a malicious plugin.
- **Arrow keys on photo pages** - on a Lumina photo page, ← and → now go to the previous and next photo of the shown gallery context, like they already did in the lightbox. A small photo-page script (`photo.js`) follows the existing ‹/› links, so the page works the same without JavaScript. The keys are left alone while a form field has focus or a modifier key is held (Alt+← stays "back").

### Changed

- **Photo placeholders are a single dimmed average colour** - while a photo loads, Lumina now shows one flat colour, the photo's average (computed in Oklab during scan from a small preview), mixed 70 % into the page background, instead of blurred gradients. The gradients were 12 radial gradients with blend modes per thumbnail on an extra sticky layer behind each River Flow photo; on iPad they made placeholders pop in randomly and scrolling stutter. Scrolling a 70-photo gallery with the CPU slowed down 6× in Chromium took 2058 ms of main-thread time with a 16.8 ms p95 frame before and 1404 ms / 8.6 ms with a single colour, the same as without any placeholder (1577 ms / 8.5 ms). Loaded photos look the same as before; lazy loading is unchanged. Templates read the colour as `image.color` (`#rrggbb`, replacing `image.placeholder`); Lumina writes it as `--image-color` and its strength is the `--image-color-strength` custom property. The next scan re-reads every photo's metadata once to compute the colour; images are not re-encoded.
- **`compress` is much faster and skips unchanged files** - the ownership record of the compressed files was re-read and rewritten after every single file, so time grew quadratically with the site size. It is now kept in memory and saved in batches, and files are compressed in parallel. Each compressed file also records its source's SHA-256 and length, so a second `compress` without a render in between keeps unchanged `.gz`/`.br` files. On a 2,047-file test site the first run went from 138 s to 11 s, a repeated run from 182 s to 2.4 s. The summary shows `Compressed` and `Unchanged`, and only sidecars whose page is gone are removed. `generate pages` still clears all sidecars before rendering, so the first `compress` after a render recompresses everything.
- **A plugin that fails during startup is skipped** - if a plugin throws while registering its services, Revela now drops it completely (no services, no commands), prints one warning with the reason and carries on. Before, the plugin stayed half-registered. Startup warnings and errors from plugin loading now go through the normal console log instead of raw `Console.Error` output.
- **Consistent exit codes** - Ctrl+C now exits with **130** everywhere (direct commands, commands started from the interactive menu, `serve`), SIGTERM with 143, and a plugin configuration conflict with **2** (configuration problem) instead of 1. See the Exit Codes section of the CLI reference.
- **Release builds load only installed and bundled packages** - scanning Revela's own program folder for plugin DLLs now happens only in the `Development` environment (F5 debugging), so a stray DLL next to `revela.exe` is no longer loaded.
- **EXIF capture times are camera time** - the time a photo was taken is now kept as the camera's local wall-clock time instead of being marked as UTC (`2022-07-31T22:22:22`, no `Z`); a recorded `OffsetTimeOriginal` stays available in the raw EXIF data. Sorting, `format_date`, statistics and the calendar are unaffected. The next scan re-reads metadata once; images are not re-encoded.
- **revela.website explains how Revela is used** - the home page has the claim "Reveal what *you* see." next to the logo, a "How it works" section with real captures of the menu and a build, notes that the site is built locally and published wherever you like and that originals stay untouched, and speed claims replaced by a dated Lighthouse measurement. All call-to-action links share one light style (gradient outline for actions, arrow text links for "read on"); body text uses a softer tone; docs headings no longer skip a level. The FAQ answers whether the site is online after a build, whether originals change and which files Revela reads; the images guide adds export recommendations for Capture One, Lightroom and other photo editors.

### Removed

- **Placeholder configuration and CSS-only LQIP** - `generate.images.placeholder` (`strategy`: `csshash`/`none`) and the `--lqip` hash decoder in Lumina are gone; every photo gets its colour, with nothing to configure. A leftover `placeholder` block in `project.json` is ignored; remove it at your convenience.
- **Plugin access to configuration internals (SDK)** - `IPlugin.ConfigureConfiguration` is gone: no plugin used it, and configuration sources belong to the host. `IConfigService` and `PluginConfigSection` moved from the SDK to Core, out of plugins' reach. Plugins write their settings through `IPluginSettingsWriter<T>` instead.
- **`PackageOptions` (SDK)** - package loading options are host-internal now and no longer part of the public SDK.

### Fixed

- **`packages refresh` reads nuget.org search results again** - nuget.org lists package authors as a list, which made the whole nuget.org feed fail to load into the package index. Authors are now accepted as a list or as plain text.
- **`config feed add` refuses insecure feeds** - a plain `http://` feed URL (or any URL other than `https://`) was saved and then skipped by every package command. It is now rejected straight away with an explanation; local folders, network shares and `http://localhost` still work.
- **Navigation labels are no longer headings** - Lumina's overlay menu and footer navigation rendered their group labels ("Docs", "Showcase", …) as `<h2>`. The overlay menu comes before `<main>`, so every page's outline started with those labels instead of the page's `<h1>`, which confuses screen-reader heading navigation and search engines. The labels are now plain text (`<p>`) with the same look; this applies to Lumina and the revela.website override. A theme override of `Partials/Navigation.revela` that keeps `<h2>` labels should switch to `<p>` too.
- **revela.website docs sidebar shows every level** - the docs sidebar listed only two levels below Docs, so third-level pages such as Guide → Source Structure → **Static Files** and Themes → Website Example could only be reached through links in the text. It now renders the docs tree recursively (indented per level; still collapsed behind the "Docs menu" toggle on phones), and the theme guide's `docs.revela` example uses the same recursive pattern.
- **Showcase sample photos have titles and alt text** - the 14 test cards in `samples/showcase` had no title, so every photo rendered with an empty `alt` and a file-name label. They now carry an XMP title and description (the documented metadata Revela reads, embedded without re-encoding) that describe what the cards actually show, e.g. "Canon EOS R5 test card, 24 mm, f/8, ISO 100".
- **Calendar pages read their front matter like every other page** - the Calendar plugin evaluated `_index.revela` front matter in one go, so one failing line (e.g. `x = missing.value`) or another plugin's dotted key (`gallery.options.columns = 3`) before the `calendar.*` keys crashed `generate` and the calendar check. It now uses the core's front matter evaluation (shared source, no SDK change): a failing line is skipped and dotted keys get their parent objects.
- **Calendar `.ics` files must be inside the source folder** - a `calendar.source` pointing outside it (`../../x.ics` or an absolute path) now stops the calendar step with a hint, and `revela check calendar` reports it; the file is never read. "Today" in the calendar comes from the host's clock (`TimeProvider`), which makes it testable.
- **Custom data file names for Calendar and Statistics work** - a page with `data.calendar = "rentals.json"` or `data.statistics = "camera-stats.json"` rendered no data, because the plugins always wrote `calendar.json` / `statistics.json`. They now write the name the page asks for. Names must be a bare `*.json` file name; anything with folders or `..` is refused by the plugin and ignored with a warning when rendering.
- **Downloads have size limits** - Source.OneDrive caps API responses at 10 MB and each downloaded file at 1 GB, and disposes every HTTP response (one token response leaked before). Source.Calendar caps iCal downloads at 10 MB. Exceeding a limit stops with an error and keeps the previous local file.
- **More private and reserved addresses are blocked for source plugins** - `UrlSafety` now also rejects `0.0.0.0/8`, `192.0.0.0/24`, the TEST-NET and benchmarking ranges, `240.0.0.0/4`, the broadcast address, IPv6 documentation, NAT64/6to4/Teredo addresses that embed a blocked IPv4 address, and every `*.localhost` host name.
- **Feed URLs no longer leak credentials into logs** - package commands log feed URLs without user info, query string or fragment, and `revela config feed add` refuses URLs that contain credentials (`revela.json` is plain text).

### Dependencies

- **Microsoft.CodeAnalysis.BannedApiAnalyzers 5.6.0** - new SDK package dependency that flows only its analyzer (no compile or runtime assets); it reports the plugin configuration ban.

## [0.0.1-beta.21] - 2026-10-03

### Added

- **Theme changes reach visitors immediately** - `asset_url` now adds a short fingerprint of the file content to theme CSS and JavaScript links (`_assets/main.css?v=3f2a9c1d`). When you change a stylesheet or script, its link changes too, so browsers load the new file on the next page view, even a site installed as a home-screen app on a phone, where clearing the cache is impractical. Unchanged files keep their link and stay cached. Your web server can therefore cache `/_assets/` for a year (`Cache-Control: public, max-age=31536000, immutable`); the deployment guide and its Caddy example now recommend that, and `revela serve` caches versioned asset links the same way. Themes should link their assets only through `asset_url`.
- **`avifEffort` and `webpEffort`** - `generate.images.avifEffort` (0–9, default 2) and `webpEffort` (0–6, default 4, the encoder's default) set how much CPU time the encoder spends to make each file smaller. `avifEffort: 4` encodes AVIF as earlier versions did, for files up to about 15 % smaller at about 6–7× the encoding time. Changing an effort re-encodes only that format's files, like a quality change. Out-of-range values are reported by `revela check` and stop other commands with the configuration-problem panel.
- **`maxSize`: limit the largest image** - every photo also gets its full resolution for zooming, which is the slowest image to encode and the largest file. `generate.images.maxSize` (pixels, measured like the theme's sizes, in Lumina the longest edge) gives photos larger than the limit an image of that size instead; smaller photos keep their full resolution. `3840` (4K) saves 20–35 % of the time (8 photos with AVIF effort 4: 33.6 s → 21.6 s; with effort 2: 9.5 s → 7.4 s), but zooming shows no more detail than 3840 pixels. The default `0` keeps full resolution. Changing it re-encodes only the photos larger than the old or the new limit; `revela clean images` removes their unused full-resolution files.
- **Photo pages link back to every gallery the photo appears in** - the footer line (previously "Tags:", which listed gallery names as plain text) is now "Seen in:" / "Zu sehen in:" and each gallery or page is a link to the photo's position there. It was renamed because real keywords now come from XMP.
- **`[[photo: …]]` places one photo in your text** - on its own line, `[[photo: Years/2018/002190.jpg]]` shows the photo at the full width of the text, linked to its photo page; the photo page's × returns to that page, right at the photo. `[[photo: … | gallery]]` links to the photo page with its usual gallery context instead. The path is found like a Markdown image (page folder, `_images/`, source path) and may contain spaces. The photo page is created even when the page uses the lightbox or the photo lives only in `_images/`. Adding a `[[photo]]` never changes the links of existing `[[gallery: …]]` blocks. Themes render it with the new optional `Partials/PhotoFigure.revela` (Lumina ships it); themes without it get the content image wrapped in the link. Photo pages list each gallery name only once.
- **Ratings, keywords, titles and descriptions from Capture One and Lightroom (XMP)** - the scan now reads the XMP metadata that photo managers write into exports: star rating (`xmp:Rating`, -1 to 5), keywords (`dc:subject`), title (`dc:title`) and description (`dc:description`, the `x-default` language preferred). Filters get `rating`, `keywords`, `title` and `description`, so `filter = "rating >= 4 | sort random | limit 15"` and `filter = "contains(keywords, 'Startseite')"` work (`contains` on keywords matches whole keywords, ignoring case); `sort rating desc` and gallery `sort = "rating:desc"` list unrated photos last. Templates get `image.keywords` and `image.rating`; `image.title`/`image.description` now come from XMP and fall back to the EXIF Windows title and `ImageDescription`. Lumina uses the title for the photo label, alt text and hidden heading, and shows the description below the label; keywords are not published. Broken or oversized XMP is ignored without failing the scan. Include the metadata in your export (Capture One: export recipe → Metadata). The next scan re-reads the metadata of every photo once; images are not re-encoded.

- **Lumina: open the menu from your text, and theme-styled text links** - links in page text now use the theme's colors with a quiet underline instead of the browser's blue. A `<button type="button" popovertarget="site-menu">…</button>` in Markdown opens the site menu without JavaScript and looks like a link. A content image linked to its photo page gets no text underline and a focus ring around the picture, and content images have square corners like the gallery photos. The pages guide shows how, and also documents `[[gallery]]` for text after the photos and photos in the text.
- **`sort random` in filters** - `filter = "all | sort random | limit 15"` shows a random selection, for example on the home page. The order is chosen when the site is built, so every `revela generate all` (or a scheduled nightly run) gives a new selection; `sort random` takes no `asc`/`desc`.
- **Localized 404 page** - `generate pages` writes a `404.html` to the output root from the theme's new optional `Body/NotFound.revela` (Lumina ships it in English and German, keys `notfound.*`). It uses the site layout with root-absolute links and assets so it works at any missing URL, is marked `noindex`, and stays out of navigation, the sitemap and the page count. Override it with `revela theme extract Lumina --file Body/NotFound.revela` or a hand-written `source/_static/404.html`; themes without the template produce none. `revela serve` now answers missing files with this page and status 404, like a production host. The deployment guide shows the Caddy, nginx and Apache setup and a caching policy.
- **Canonical links and Open Graph metadata on every Lumina page** - with `baseUrl` set, gallery, text and photo pages emit `<link rel="canonical">` and `og:url`; all pages carry `og:type`, `og:site_name`, `og:title`, `og:description` and `og:locale` (new `og_locale` template variable, e.g. `de_DE` from `site.language`). Galleries use their cover (or first) image as `og:image`.
- **Theme UI localization** - `language` in `site.json` now also selects the theme's own text: Lumina's menu, photo viewer and lightbox labels, screen-reader EXIF labels, the Statistics page and Calendar legend defaults ship in English and German. Themes and extensions provide flat `Locales/<language>.json` files (namespaced keys such as `photo.close`, `statistics.overview`) and render them with the new `t "key" args…` template function; lookup tries the exact language (`de-CH`), then the neutral one (`de`), then `en`, and shows the key itself when missing. Project files in `themes/<Theme>/Locales/` (extensions: `Locales/<Prefix>/`) override individual keys; `revela theme extract --file Locales/de.json` and `revela theme files` include them. `format_date` and `format_filesize` follow the site language. Statistics entries the plugin synthesizes (months, orientations, "Other") carry a translation `key`; Calendar labels that are not set in front matter come from the theme instead of fixed English defaults.
- **Inline galleries and explicit photo viewers** - place `[[gallery]]` blocks in page content and choose `page`, `lightbox`, or `none` through theme defaults, project configuration, or page frontmatter. Dedicated `/photo/` pages participate in the sitemap; occurrence-specific navigation returns visitors to the selected gallery position. Lumina supports native dialog opening and closing without JavaScript in browsers with invoker-command support, with optional JavaScript navigation and zoom enhancements.
- **First-class `check` command group** - run individual checks or collect diagnostics with `check all`. Plugins contribute checks through `ICheck`; generation steps validate their own prerequisites rather than running a hidden preliminary check phase.
- **Derived-artifact lifecycle coordination** - generators invalidate dependent artifacts before replacing their inputs. Compression, statistics and calendar participate so stale derived files are not left serving outdated content. Every artifact declares its kind (`ArtifactKind.Cache`, `Output` or `Durable`), Revela core registers its own artifacts like a plugin, and `IArtifactLifecycle` gained `InvalidateAsync(artifact)` for an owner's clean command and `InvalidateAllAsync(kinds)` for the generic ones. `ProjectPaths.GetOwnerDirectory(owner)` gives each owner its folder `.revela/<owner>/`; the owner is the first part of its artifact ids (`core/manifest`, `statistics/data`, `calendar/data`, `compress/precompressed-site`).
- **`absolute_variant_url` template helper** - resolves an image variant against the current page, asset path and site origin. Photo-page Open Graph images now point to an image file rather than an HTML photo page.
- **Trim-safe template and configuration generators** - `[RevelaTemplateModel]` exposes template models without runtime property reflection; generated configuration-key constants keep configuration writers aligned with serialized names.
- **`IConsoleCapabilities` SDK service** — new `Spectara.Revela.Sdk.Hosting.IConsoleCapabilities` is the single source of truth for "is this an interactive terminal?". Exposes `IsInteractive` (stdin + stdout interactive — gate prompts/menus) and `CanRenderLive` (stdout can render animated output — gate `AnsiConsole.Live` progress displays). Replaces scattered `Console.IsOutputRedirected` / `Environment.UserInteractive` checks with one injectable, fakeable contract that the host and plugins share. Registered idempotently in `HostBootstrap`.
- **`<meta name="generator">` tag in Lumina layout** — the layout now emits the standards-compliant `<meta name="generator" content="Revela {version}">` in the document `<head>`. Standard mechanism used by Hugo, Jekyll, Astro and friends; visible to web telemetry (BuiltWith, Wappalyzer) without forcing visible branding on the photographer's site.
- **`revela` global template variable** — exposes build-time identity to every template via `IBuildInfo`. Currently `revela.version` (informational version string). ([#6](https://github.com/Spectara/Revela/issues/6))
- **`revela info`** — new diagnostic command printing a Revela summary panel (version, edition, runtime). The Standalone edition lists its included plugins and themes with their versions; the Full edition points to `revela plugin list` and `revela theme list`. ([#23](https://github.com/Spectara/Revela/issues/23))
- **`IBuildInfo` SDK service** — new `Spectara.Revela.Sdk.Hosting.IBuildInfo` interface (with `HostKind` enum: `Full` / `Standalone`, matching the published editions) exposes the immutable build-time identity of the running host. Single source of truth for `--version`, `revela info`, and any plugin that needs to branch on host kind (e.g. self-update plugins hiding themselves in the Standalone edition). Detected via `Revela.HostKind` assembly metadata attribute set in `Cli.Embedded.csproj` — sidesteps the `AssemblyName="revela"` collision that makes name-based detection impossible. ([#23](https://github.com/Spectara/Revela/issues/23))

### Removed

- **Lightbox "click outside to close"** - the lightbox no longer declares `closedby="any"`; it never worked because the lightbox fills the screen. Close it with × or Escape.
- **`revela info plugins` / `revela info themes`** - they duplicated `revela plugin list` / `revela theme list` and showed different results (local `themes/` folders were missing). Use the list commands.
- **Template variables `page_content` and `galleries`** - use `gallery.body` for the page's Markdown body and the `$galleries` data source for all galleries. `image.variants` is no longer visible to templates.
- **Built-in fallback templates** - a theme without a layout (or ContentImage partial) now stops the build with a clear message instead of rendering pages with decade-old fallback markup (Bootstrap from a CDN, English labels, outdated image URLs).
- **Loose Markdown files** - stray `*.md` files in gallery folders were scanned, hashed and stored but never rendered; they are no longer read. Page text belongs in `_index.revela`.
- **Unused files and settings** - `{id}.meta.json` next to installed packages (written, never read), the `defaults.theme` and `checkUpdates` keys in new `revela.json` files, and the plugin `Version = "1.0.0"` placeholders.
- **SDK leftovers** - `RevelaConfigAttribute.ValidateDataAnnotations` (had no effect), `ErrorPanels.ShowSourceDirectoryNotFoundError`, `ErrorPanels.ShowPortError` (now inside the Serve plugin), `PipelineOrder.Calendar`/`PipelineOrder.Statistics` (plugins own their slots), `CommandDescriptor.InlineInMenu`/`InlineDefaultActionLabel` (the menu has no inline submenus any more), `PackageMetadata.PreviewImageUri`/`Tags` and the theme manifest `previewImage`/`tags`/`version` fields, `IFileHashService`, `GlobalDefaultsConfig`, `GlobalSettingsConfig`, and the unused `IRenderService`/`ITemplateEngine` methods.
- **`theme.variables` mechanism (Expose legacy)** — the per-theme key/value variable dictionary in `manifest.json` (and the corresponding `{{ theme.* }}` template context) has been removed. It was an artefact of Expose's 2014-era sed-regex templating; in 2026 visual customization is solved natively by CSS Custom Properties (`Assets/main.css` already uses `light-dark()`, `clamp()`, etc.) and user-owned text belongs in `site.json`. Net surface reduction: removed `ThemeManifest.Variables`, `ThemeJsonConfig.Variables`, `IThemeVariablesProvider` (and impl), three template-context entries in `RenderService`, and the related test assertions. Theme-customization docs (EN + DE) rewritten to point users to CSS Custom Properties for design tokens and `site.copyright` for footer text. ([#6](https://github.com/Spectara/Revela/issues/6))
- **Hardcoded "powered by Revela" footer credit** — Lumina's footer no longer ships a default attribution line pointing to `revela.website`. The footer now renders only `{{ site.copyright }}` — the photographer owns what appears there. Project attribution stays discoverable via the new `<meta name="generator">` tag (invisible to end users, visible to web telemetry — exactly how Hugo, Jekyll, and Astro handle it). ([#6](https://github.com/Spectara/Revela/issues/6))

### Changed

- **AVIF defaults: quality 75 and effort 2, about 3.8× faster builds** - after a side-by-side of four very detailed photos showed no visible difference to AVIF 80 at effort 4, `revela config image` and the setup wizard suggest AVIF 75 (was 80), and `avifEffort` defaults to 2 (the encoder used 4). AVIF 80 files were larger than WebP 85; AVIF 75 files are about as large as WebP 85 on typical photos (33 random photos, 2560 px) and about 18 % smaller on the detailed test photos, while measuring closer to the original. A build of 33 photos with AVIF, WebP and JPG took 27 s instead of 101 s; effort 2 files range from about 2 % smaller (very detailed photos) to about 15 % larger (typical photos) than effort 4 at the same quality. **Projects with AVIF re-encode their AVIF files once** after the update (JPEG and WebP files are kept); set `"avifEffort": 4` to keep the existing AVIF files instead. A quality already set in `project.json` is not changed.
- **Faster image processing** - JPEG and WebP files are byte-identical to before, so updating does not re-encode them. Measured on the owner's photos (`generate images --force`, median of 3, main → this release): JPEG-only, 33 photos: 2 cores 27.7 s → 23.0 s (−17 %), 4 cores 20.6 s → 13.2 s (−36 %), 32 threads 9.1 s → 7.7 s (−15 %); AVIF + WebP + JPG at the same AVIF effort, 8 photos: 2 cores 307 s → 292 s (−5 %), 4 cores 119 s → 116 s (−3 %), 32 threads 34.7 s → 33.6 s (−3 %). What changed: the conversion from an embedded sRGB profile to sRGB is skipped when it changes no pixel (checked once per profile over all 16.7 million colors, then per image against the few colors it does change, so output stays exact); each size is resized once for all formats instead of once per format; without AVIF, about one photo per CPU core is encoded with one or two threads each (with AVIF the previous split stays: the AV1 encoder uses extra threads well, and its output depends on the thread count); at most one photo per GB of memory is encoded at a time; and the scan computes placeholders from a small preview instead of decoding every photo at full size (33 photos: 5.3 s → 2.8 s). The next scan re-reads image metadata once (a few placeholders change by one step).
- **SDK only exposes what plugins and themes need** - host-only contracts (package sources and installers, command providers, the setup wizard, the manifest repository, theme service and registry, template and asset resolvers, the global config manager) moved out of the SDK into Revela itself; the SDK has 87 public types instead of 120. Public SDK changes are tracked with `Microsoft.CodeAnalysis.PublicApiAnalyzers`: adding or removing a public member fails the build until `src/Sdk/PublicAPI.Unshipped.txt` is updated.
- **Plugins read the scan through `IManifestReader`** - `TryLoadAsync()` returns a read-only snapshot, or nothing when there is no usable scan, so plugins no longer hard-code the manifest's location and a missing or outdated scan says "run generate scan" instead of "no images".
- **One result type for steps and invalidators** - `PipelineStepResult` and `ArtifactInvalidationResult` are now `OperationResult`; the `ValidationDiagnostic` factory argument `hint:` is now `suggestion:` like the property.
- **Configuration sources are exactly the documented ones** - property defaults → `revela.json` → `project.json` → `site.json` → `logging.json` → `SPECTARA__REVELA__*` environment variables. `appsettings*.json`, unprefixed environment variables and command-line values are no longer read as configuration. Environment variables now also apply to `plugin install`/`theme install` (feeds) and to logging (`SPECTARA__REVELA__LOGGING__LOGLEVEL__DEFAULT=Debug`). Revela writes `revela.json`, `project.json` and `site.json` through one safe writer (validate, write to a temporary file, replace atomically, reload).
- **No prompts without a terminal** - in CI, pipes or Docker without `-it`, commands that would ask for input exit with 1 and name the options to pass instead: `revela` without arguments, `config project/site/theme/image/sorting/paths`, `config feed remove`, the plugin `config serve`/`config statistics`/`config onedrive`, `plugin`/`theme install` and `uninstall` (use `--yes`), `theme extract` (use `--force` to overwrite) and `create page`. `source onedrive sync --clean` asks in a terminal and otherwise needs the new `--yes` flag. `generate compress` and `source onedrive sync` print plain progress lines when the console cannot show a progress bar. Plugin config commands need a project, since they write `project.json`.
- **`theme install` works like `plugin install`** - it reads the package type from the package itself, no longer needs `packages refresh` first, and points to the other command when the type is wrong. Short names (`Lumina`, `Serve`) resolve to package IDs the same way everywhere.
- **One sort order for folders and filters** - folder galleries now sort through the same engine as filter galleries and `[[gallery: …]]` blocks. Photos without the sort field (no rating, no date) always come last, in both directions, ordered by the fallback field and then the file name; text compares ignoring case. A page `filter = "… | sort random"` is shuffled again on every build, like `[[gallery: … | sort random]]`.
- **Faster page rendering** - templates and partials are parsed once per build instead of once per page, and `site.json` is converted once per build.
- **Manifest format 5** - the scan cache dropped fields nobody read; the first build after updating re-reads image metadata and processes all images once.
- **Plugins and themes report their real version** - `revela plugin list` and `revela theme list` show each package's version instead of `1.0.0`, and the OneDrive and calendar sources send `Revela/<version>` as User-Agent.
- **Lumina: one set of responsive-image helpers** - thumbnails, content images, photo pages and the lightbox build `srcset`/`sizes` through the shared `Partials/ImageHelpers.revela` and `variant_url`, so they can no longer drift apart. The templates avoid Scriban built-ins that Native AOT could trim. Navigation marks the current page with `aria-current="page"` instead of a CSS class, and photo page and lightbox share one previous/label/next layout.
- **Clean steps report failures** - a clean step that cannot delete a file now ends with an error instead of reporting success.
- **Website onboarding for photographers** - revela.website now leads with plain language and a Download button, adds a six-step "Your First Site" quickstart, turns the docs hub, Get Started and Showcase indexes into clickable cards (with screenshots), lists Windows ARM64 and Linux ARM64 downloads, adds a developer orientation page, and corrects outdated FAQ answers (image sizes, local themes need `theme.json`).
- **Breaking: plugin settings move below `plugins:<key>`** - each plugin declares its own key (`plugins.serve`, `plugins.statistics`, `plugins.oneDrive`, `plugins.calendarFeeds`) instead of a package-ID section such as `Spectara.Revela.Plugins.Serve`; environment variables become `SPECTARA__REVELA__PLUGINS__<KEY>__<SETTING>` (e.g. `SPECTARA__REVELA__PLUGINS__SERVE__PORT`). The SDK generator rejects other plugin/theme sections at compile time (`REVELA001`/`REVELA002`), plugin loading fails when two packages claim the same key, and unclaimed keys produce a warning. The unused `IPageTemplate.ConfigSectionName`/`ConfigProperties`/`HasConfigCommand` and `TemplateProperty.ConfigKey` SDK members are removed.
- **Breaking: dependencies move to `dependencies.packages` / `dependencies.feeds`** - `revela.json` and `project.json` now share one shape: `"dependencies": { "feeds": { name: url-or-folder }, "packages": { packageId: exactVersion } }`. To convert, move every entry of the old root `themes` and root `plugins` maps into `dependencies.packages` (same ID and version; replace `"latest"` with a real version or leave it to be resolved) and move `packages.feeds` to `dependencies.feeds`. The root `plugins` node is no longer read as dependencies. `restore` now installs any declared package ID (including third-party packages), resolves `theme.name` through installed theme manifests, and uses the official `Spectara.Revela.Themes.<name>` package only as a fallback. Inside a project, `plugin install`/`theme install` (and the setup wizard) record the exact installed version only in `project.json`, outside a project only in `revela.json`; uninstall removes the package from that same file, and `restore` pins only what the project itself declares. Feeds declared only in `project.json` require confirmation, or `--allow-project-feeds` on `restore`, `plugin install` and `theme install` in non-interactive runs. SDK: `PackagesConfig` is merged into `DependenciesConfig`.
- **Standalone releases use Native AOT** - `Cli.Embedded` is trimmed and compiled to a native executable with bundled plugins and themes. The Full release keeps dynamic NuGet plugin loading and a managed self-contained CLI.
- **Breaking configuration and template changes** - site language moves from `project.json` to `site.json`; the calendar defaults to that language unless explicitly overridden. Image identity is exposed as `image.slug` instead of `image.url`, and `assets_basepath` replaces `image_basepath`. Templates use `page_url`, `asset_url`, `variant_url`, `absolute_url`, and `absolute_variant_url` for their respective destinations.
- **Explicit theme viewer capabilities** - base-theme manifests declare supported `photoViewers` and a `defaultPhotoViewer`. Custom page bodies opt into gallery membership with `[[gallery]]`; photo templates are required only for themes that declare page-viewer support. Stylesheets can be limited to the page types that need them.
- **JSONC configuration** - user-facing JSON configuration accepts comments and trailing commas. Missing site configuration and malformed configuration files produce actionable CLI diagnostics.
- **Image generation progress and concurrency** - a lock-free progress display replaces the worker grid, smaller variants are processed first, and libvips concurrency is capped to avoid oversubscribing AVIF encoding. Sites without images complete the image step without an error.
- **Fresh precompressed responses** - the development server negotiates available compressed variants and ignores stale ones when their source file has changed.
- **Documentation and samples** - the website documents the current URL helpers, inline galleries, viewer modes, configuration ownership and plugin artifact invalidation. Showcase demonstrates all three viewer modes.
- **`revela --version` is now human-readable and host-kind aware** — the System.CommandLine default action is replaced with a renderer that prints `revela 1.0.0 (.NET 10.0.7) — Full edition` (or `— Standalone edition`). Identical to the first line of `revela info`, so both surfaces report the same identifier. ([#23](https://github.com/Spectara/Revela/issues/23))
- **Welcome panel slimmed down** — the ASCII-art Revela logo is removed from interactive startup (it was off-brand vs. the actual aperture wordmark and added ~6 lines of friction on every menu render). The welcome panel header is now `Revela`; the redundant `Version` line and the `Modern static site generator for photographers` tagline are gone. Version data lives in `revela info` (canonical for both CLI and TUI users). The first-run panel is unchanged. ([#23](https://github.com/Spectara/Revela/issues/23))
- **Image processing state has its own file** - what each photo's variants were made from (source fingerprint, output version, resize mode and the quality per format) moved from the scan manifest to `.revela/core/images.json`, with its own version. Only changes to image output re-encode a photo: its source file, sizes, formats, quality, resize mode or a Revela update to the encoder; a manifest format change, rescan, rebuilt manifest or `clean cache` does not. Qualities are recorded per photo, so a run interrupted during a quality change continues where it stopped. The record belongs to the processed images: `clean output` deletes it together with the image files, so the next build re-encodes all photos.
- **Revela's own files live in `.revela/`, and the clean commands know what to keep** - Revela and each plugin keep their files in their own folder: `.revela/core/` (the list of scanned photos and how the image files were made), `.revela/statistics/`, `.revela/calendar/` and `.revela/compress/` (which `.gz`/`.br` files `generate compress` created). Nothing internal is written into the output anymore, so what you upload is only your site, and `revela serve` no longer serves files or folders starting with a dot (except `/.well-known/`). The clean commands ask Revela and every plugin to remove their data by what it is, not by folder: `revela clean cache` removes what Revela rebuilds quickly from your photos (the scan, Statistics and Calendar data) and keeps the output, so no photo is encoded again; `revela clean output` removes the generated site with everything that describes it (image files and the record of how they were made, compressed files and their record), so the next build encodes all photos; `revela clean all` does both. Data a plugin marks as durable because it is expensive or impossible to recreate is never removed by these commands, only by that plugin's own clean command. Add `.revela/` to your `.gitignore`; on a build server keep it together with the output, and back it up if a plugin keeps durable data there.

### Fixed

- **Invalid settings no longer crash before a command starts** - commands read some settings while they are set up; an invalid value there (for example `generate.images.avifEffort: 12`) printed a stack trace instead of the configuration-problem panel with exit code 2.
- **Sharp zoom on iPad and iPhone** - Safari decodes large photos only as sharply as their size on the page needs, and a CSS transform does not count, so a zoomed photo stayed soft there while Chrome and Edge showed it sharp. Once a zoom comes to rest, Lumina now lays the photo out at its zoomed size (same position), so Safari decodes it in full; pinching and panning still use the smooth transform.
- **Zoom on iPad and iPhone loaded the wrong file first** - before switching to the full-resolution photo, Lumina preloads it invisibly. In Safari that preload ignored the AVIF/WebP sources and first downloaded the 2560 px JPEG (about 1 MB) for nothing, so the sharp photo arrived late. The preload is now set up so every browser fetches only the full-resolution file in its best format. Checked in WebKit and Chromium.
- **Installed web app and notched phones** - added to the home screen (for example Edge on Android 15), Lumina pages ran under the gesture bar: the photo page's footer was partly hidden, the photo shifted up a little when scrolling to it, and the system bars stayed light in dark mode. Lumina now uses the whole screen (`viewport-fit=cover`) and keeps the header, photo, photo navigation, × button, footer, menu and lightbox clear of the system bars; `theme-color` follows the light or dark page background. In a normal browser tab nothing changes.
- **Text contrast (WCAG AA)** - Lumina's light grey text (navigation, footer, captions) reached only 3.9:1 on the light background, and the footer's section headings ("Years", "Pages") were faded further to about 4:1 on black. The light grey is a touch darker in light mode (4.7:1), the extra fading is gone; dark mode is unchanged. Checked with axe on home, gallery, photo and statistics pages in both color schemes.
- **Thumbnail placeholders** - gallery thumbnails show their blurred preview again while the photo loads (the rule had become invalid CSS), and images in page text now get one too.
- **Keyboard access to photos** - visitors using a keyboard can tab to every gallery photo and open its photo page; the focused photo is outlined.
- **Smaller images in page text** - images in your page text download at the width of the text column instead of the full screen width.
- **Steadier scrolling on phones** - galleries no longer shift while iPhone toolbars hide or show, and a zoomed photo no longer springs back when they do.
- **Menu on older Safari** - the menu no longer covers the menu button in browsers without CSS anchor positioning.
- **Home page title** - a home page without its own title shows the site name once in the browser tab instead of "Site - Site"; its social preview image is the cover or the first photo it shows.
- **Calendar page as home page** - shows its text.
- **revela.website glass footer** - content pages had a solid footer because the override lost to Lumina's rule.
- **`packages search` finds packages again** - it read the index from a different file than `packages refresh` wrote, so it always reported a missing index (also in beta.20).
- **A statistics or calendar page as home page shows its data** - the home page was rendered by separate code that skipped `data` sources and the page body.
- **No English "Home" in your site** - when the root `_index.revela` has no title, the home page uses the site title (then the project folder name) in the page title, Open Graph data and the photo pages' "Seen in" links.
- **`revela config site` keeps your settings** - editing `site.json` no longer drops keys the theme's template does not list, such as `language`.
- **Feed changes apply immediately in the interactive menu** - after `config feed add`, an install in the same session sees the new feed.
- **Installing and uninstalling packages is blocked in the interactive menu** - the running menu has the package files loaded, so replacing them could fail halfway on Windows or leave Revela out of sync with disk. Use the command line, or the setup wizard for packages that are not installed yet.
- **First-run detection** - reading the global configuration no longer creates `revela.json`.
- **No stale calendar data** - removed calendar pages no longer leave old `calendar.json` files behind, and a rescan clears calendar data like statistics data; a broken `.ics` keeps the last good data.
- **Required page options** - `revela create page` stops with an error when a required option such as the calendar `--source` is missing.
- **`[[photo]]` alt text** - in themes without `PhotoFigure.revela` the photo's title or description is used, never its file name.
- **Local themes no longer pose as packages** - a copied theme in `themes/` used the official package ID of the theme it came from.
- **Correct hints** - messages no longer point to the removed `revela init`, the non-existent `config theme select` or `plugin install` for themes.
- **Installing the wrong package type no longer overwrites files** - `plugin install` of an installed theme (or the reverse) is rejected before anything is written.
- **Blank theme names** - a theme name of only spaces now falls back to Lumina everywhere instead of in some commands only.
- **Theme photo viewers** - `theme.json` accepts only `page`, `lightbox` and `none`, not numbers; a manifest without `_meta` no longer crashes plugins.
- **Linux: Revela could take minutes to start, or hang, in large project folders** - all configuration files were loaded with "reload on change", and on Linux that watches every sub-directory of the project (photos, output, cache) one by one. Even `revela --version` in a big folder on a slow or network drive never finished; it now answers in under a tenth of a second. Revela no longer watches its configuration files; commands that change them (`config`, `config site`) reload the configuration themselves, so the interactive menu still picks up the new values.
- **iPhone/iPad: the page kept jumping back to the photo you returned from** - after closing a photo with ×, the gallery page scrolled back to that photo whenever the scroll momentum ended. Lumina scrolled `<body>` instead of the page, and iOS Safari only forgets a `#photo-…` target when the page itself is scrolled, so every layout change (for example a lazy image finishing) re-applied the jump. The document now scrolls, which also lets mobile toolbars collapse and fixes the scroll progress bar at the top, which had stayed empty since September. Returning to a photo now lands it below the sticky header instead of under it. The revela-website moved its background glow to a fixed layer, because iOS ignores `background-attachment: fixed`.
- **iPhone: photos showed through the gaps of the River Flow grid** - on iOS Safari the sliding photo of the row above was visible between the tiles of the next row, on part of the grid only (on test.kirk.one the first nine of 15 photos). The tiles hide that overflow with a background-coloured edge painted outside the tile; it was an `outline`, which iOS Safari apparently skipped on some composited tiles. It is now a spread `box-shadow`, which Chromium and WebKit render identically; the grid filler, gallery headings and footer use the same technique. Not reproducible in desktop WebKit, so it needs confirming on a real iPhone.
- **Returning from a photo opened in a `[[gallery]]` block landed at the top of the page** - the first `[[gallery]]` block without a filter prefixed its photo ids with `bare-1-`, but the photo page's × and "Seen in" links pointed to the plain id, so the browser could not find the photo (e.g. on a home page with text above and below the photos). The first block now uses the plain id; only repeats of the same block get `bare-2-`, `bare-3-`. A new test checks that every link on every photo page lands on an existing anchor.
- **Statistics heatmap overflowed on narrow phones** - the month headings used font sizes Lumina does not define and grid columns that could not shrink below their label, so at 320–360 px "Nov" and "Dez" stuck out on the right. The columns shrink with the cells now, and when the heatmap is narrower than 300 px it shows month initials (screen readers still get the short names).
- **Lumina's JavaScript reviewed and trimmed** - `zoom.js` no longer registers mouse and resize listeners on `window` for every photo (a lightbox gallery with 100 photos ran 100 handlers on every mouse move); mouse and pen use Pointer Events with pointer capture instead. Zoom now stops at 100 % in device pixels (one image pixel per screen pixel, so 2.5× instead of 10× for a 5654 px photo on a Retina screen): click and double-tap go straight there, and a pinch past 100 % or below the fitted size meets growing resistance (at most 25 % past the limit) and springs back on release around the point between the fingers. The script only sets CSS variables and state attributes; Lumina's CSS animates clicks and snapping and follows gestures directly, and shows the zoom cursor only where zooming works (not without JavaScript, not for photos that already fit at 100 %). `lightbox.js` returns focus to the thumbnail of the photo you closed, not the one you opened first, and opens and closes dialogs in browsers without Invoker Commands (before Chrome 135, Firefox 144, Safari 26.2). The images guide now describes zooming correctly (a click, not a double-click).
- **Zooming into a photo blinked** - the photo page and lightbox switched the visible image to the original as soon as you zoomed, so it went blank until the original had downloaded. The original is now loaded and decoded in the background first; until then the current version is shown enlarged, and it sharpens without a gap.
- **Long hexadecimal ids in photo links** - photo page and gallery fragments encoded every character as four hex digits (`#photo-i-006a0061…`). They are now readable and still collision-free: `/` becomes `_`, the context separator is `.`, and only characters outside `a-z 0-9 -` are escaped (`~xxxx`). Example: `#ctx-r.photo-1`, `#photo-i-jahre_2018_002190`. Old fragments in shared links fall back to the photo's gallery context.
- **`generate pages` failed after `generate scan` on sites with a statistics or calendar page** - a scan removes plugin data that may be out of date, and the statistics and calendar templates then crashed on the missing data, which aborted every page. Those pages now render with a short localized notice ("No statistics yet."), and the console warns which data file is missing and which step creates it. `generate all` was not affected.
- **Heading levels skipped from `h1` to `h3`** - Lighthouse reported "Heading elements are not in a sequentially-descending order" on every Lumina page, because the navigation group labels in the footer (and menu) were `<h3>` directly after the page `<h1>`; calendar month names had the same problem. They are now `<h2>`, styled exactly as before. The header, menu and footer navigation also carry distinct, localized `aria-label`s, so screen readers can tell the three navigation landmarks apart.
- **Photos covered the text after an inline gallery** - Lumina's River Flow layout lets each photo slide past its row while scrolling, which the footer hides at the end of a page. When a `[[gallery]]` block was followed by more text, the last row of photos slid over that text. Galleries followed by other content now clip that overflow (`overflow-y: clip`, which keeps the sticky motion); galleries at the end of a page are unchanged.
- **Config changes could fail with "Access to the path is denied" on Windows** - `project.json` and `revela.json` are replaced atomically, which Windows refuses while another reader has the file open (the configuration's own change watcher, a virus scanner or a sync client). Wizards and `revela config` commands could then lose a change at random. The replace now retries for about a second while such a short-lived reader holds the file.
- **Photo controls were hard to see in light mode** - the close button (×) and the previous/next arrows on photo pages and in the lightbox were always white with a dark shadow, so on the light theme they were barely visible. They now use the theme's text and background colors: dark with a light halo in light mode, light as before in dark mode.
- **Console output crashed on square brackets** - a project name, path, config value or error message containing `[` and `]` was read as Spectre markup and aborted the command (for example a project named `[Test]` failed in `generate scan`). These values are now escaped, and durations are always printed with a dot (`1.18s`) regardless of the system language.
- **Lumina pages had no or several `<h1>`** - gallery titles were an `<h2>` below the intro text and photo pages had no heading. Every page now has exactly one `<h1>`: the gallery title above the intro (skipped when the Markdown body has its own `# Heading`), visually hidden on the home page and on photo pages (photo title or "Photo {name}"), plus the page title on Statistics and Calendar pages.
- **Open Graph images pointed at the full-size original** - photo pages now share a generated JPEG variant (largest size up to 1920px) with `og:image:width`/`og:image:height`; canonical and `og:image` are omitted without `baseUrl` instead of falling back to relative URLs.
- **Invalid `type="image/jpg"` on `<source>` elements** - Lumina now writes `image/jpeg`, and the fallback `<img>` of gallery thumbnails and Markdown images carries a `srcset`, so browsers without AVIF/WebP still load a fitting size. Thumbnails no longer assume a 640px variant exists.
- **`html_escape` wrote umlauts as numeric entities** - text such as `Menü` was emitted as `Men&#252;`. The function now escapes only `&`, `<`, `>`, `"` and `'`; other characters stay literal in the UTF-8 output.
- **`generate all` showed standalone "Next steps" after each step** - inside the pipeline, scan, calendar, statistics, pages and images each printed hints meant for running them alone (for example "run `revela generate pages`" right before pages were rendered). Steps now omit these hints in pipeline runs (CLI and interactive menu) and the pipeline ends with one hint: preview with `revela serve` (when installed) and deploy the output folder. Standalone runs keep their hints; `generate pages` now points to `revela generate images` instead of a hardcoded `output/index.html`.
- **Interrupted image runs started over** - image processing saved its progress only at the end, so a run stopped by Ctrl+C, an error or a closed session re-encoded every photo on the next run. Progress is now saved every 25 photos or 30 seconds and when a run is cancelled or fails, so the next run continues with the unfinished photos.
- **Scan data from older versions stayed in the cache** - cached image metadata (dimensions, EXIF, placeholders) was reused as long as the source file was unchanged, so projects upgraded from beta.20 kept sideways dimensions for EXIF-rotated photos and pre-sRGB placeholder colors. The scan cache key now includes a metadata version, so the first scan after an upgrade re-reads all photos.
- **Partially extracted theme configuration was ignored** - `revela theme extract --file Configuration/images.json` (and `theme files`) used a project-root `theme/configuration/` folder that generation never read. Configuration files now go to `themes/<name>/Configuration/`, and `themes/<name>/Configuration/images.json` overrides an installed theme's image sizes (scan, `check` and `config image` alike). The theme manifest is no longer offered for partial extraction; a full extraction writes it as `theme.json`.
- **Calendar pages created with `revela create page calendar` were not recognised** - the frontmatter parser stopped at the first plugin key such as `calendar.source = "…"` (its parent object did not exist), so the `template` line after it was never read. The parser now creates parent objects for dotted keys and evaluates each line independently, and `create page` writes `template` first. The `--source` help now describes the local `.ics` file instead of a URL.
- **`revela --version` and `revela info` used internal build names** - they said "embedded build" and "use the standalone CLI", the opposite of the published edition names. They now report the Standalone or Full edition and point Standalone users to the Full edition for package management; `HostKind` is renamed to `Full` / `Standalone` accordingly.
- **Extracted themes were not usable** - `revela theme extract` copied the bundled read-only `manifest.json`, but local themes are only recognised by `theme.json`, so a renamed extraction (`revela theme extract Lumina MyTheme`) reported success and then failed with "Theme 'MyTheme' is not installed". Full extractions now write an editable `theme.json` carrying the target name (CLI and theme service alike), and `revela theme files` lists it for local themes.
- **`revela check` missed themes without image sizes** - a (local) theme without a usable `Configuration/images.json` passed the check and only failed later during scan. The theme check now reports it.
- **`asset_url` template helper returned broken links** - it hardcoded `/assets/{path}`, but theme assets are written to `_assets/` and the site base path was ignored. It now returns `{basepath}_assets/{path}` like Lumina's layout, so it works at the root, in nested pages and under a subdirectory `basePath`.
- **CLI hints pointed to wrong commands and files** - several next-step hints suggested bare `revela generate` (the pipeline command is `revela generate all`), and `config image` suggested creating `theme/images.json` instead of extracting the theme and editing `themes/<name>/Configuration/images.json`. Leftover references to the removed multi-project mode (`--project`, `projects/` folder, `Projects` feature) were removed from code comments and contributor instructions.
- **Website documentation described removed or wrong behavior** - installation, user journey, CLI reference, configuration, deployment, image, page and plugin docs no longer mention the removed multi-project mode (`projects/`, `revela projects`, `--project`) and now document the project wizard in the current folder, the Standalone/Full editions (with Full-only commands marked), `check`, `info`, calendar and package commands, `language` in `site.json`, per-format quality regeneration, the `_assets/` output layout and one Standalone CI recipe that doesn't rely on GitHub's `latest` link (all releases are pre-releases). New pages cover the Calendar and Source.Calendar plugins.
- **Lumina photo viewers downloaded the original-size variant** - photo pages and the lightbox always requested the largest variant (the full original, e.g. 6341 px / ~620 KB AVIF on a phone). They now pick a viewport-sized variant via `srcset`/`sizes` and switch to the original only when the visitor zooms in.
- **Lumina lightbox had no arrow-key navigation** - ←/→ now move to the previous/next photo in the open lightbox (progressive enhancement; Escape and focus return are unchanged).
- **Lumina thumbnail focus ring left a stray line** - the lightbox trigger drew its own UA focus ring in addition to the thumbnail ring, whose outer edge was clipped or covered by neighbouring thumbnails. The ring is now a single inset outline on the thumbnail.
- **Lumina header site name was an `<h2>` before the page's `<h1>`** - the menu button and site name are now plain text, so each page starts its heading outline with its own `<h1>`.
- **Built-in features were still packed as plugins** - `Features/Generate` and `Features/Theme` kept the plugin packaging from an abandoned "everything is a plugin" design (#24, reverted in #32), so every build produced `Spectara.Revela.Features.*` plugin packages that were bundled in the Full release and offered by the setup wizard. They are now plain built-in libraries, and the wizard's unused auto-installed "core plugin" tier is removed.
- **Plugin and theme packages built on Linux lacked their dependencies** - `Directory.Build.targets` imported `src\Sdk\Build\...` while the folder is `src/Sdk/build/`, so on case-sensitive file systems the SDK packaging target silently did not run and released packages (e.g. OneDrive) contained only the plugin assembly without `.deps.json` or private dependencies. The path is fixed, a unit test compares build-file paths ordinally on every OS, and release/test scripts now reject plugin or theme packages without their `.deps.json`.
- **Wide-gamut and CMYK photos were published with wrong colors** - variants were saved without their ICC profile but also without converting the pixels, so browsers showed Display P3 / Adobe RGB photos desaturated (placeholders too) and the original-size variant of CMYK JPEGs stayed 4-channel CMYK. Variants and placeholders are now converted to sRGB using the embedded profile (perceptual intent) after resizing. HDR gain-map JPEGs are published as their SDR image. The image output version changes, so existing variants are regenerated once.
- **Edited source images kept their stale variants** - the scan stored the new file size and modification time in the manifest before image processing compared against those same values, so replaced photos were reported as cached. Image processing now records its own fingerprint per image (source size + modification time, theme resize mode, image output version) only after all variants were written, and regenerates when it differs. Changing the theme's resize mode now regenerates affected images as well. Existing projects regenerate all images once after upgrading.
- **Theme resize modes `width` and `height` behaved like `longest`** - the unconstrained side was passed to libvips as `int.MaxValue`, which it rejects, silently falling back to a square bounding box. The side is now bounded by libvips' maximum coordinate.
- **OneDrive honours include/exclude patterns** - `IncludePatterns` and `ExcludePatterns` now filter remote files before download, using the same case-insensitive file-name wildcards as cleanup (exclusion wins). Without include patterns all non-excluded files are still downloaded.
- **Extension theme escaping** - Lumina.Statistics and Lumina.Calendar now HTML-escape EXIF-derived chart labels and calendar labels/values with `html_escape`, like base Lumina, so crafted EXIF or calendar data can no longer inject markup into generated pages.
- **Calendar page template** - `revela create page calendar` now writes `template = "calendar/page"`, the template Lumina.Calendar provides, instead of the non-existent `calendar/overview`.
- **`latest` package versions** - themes and plugins recorded with version `latest` (setup wizard, `plugin install` without an index entry) now restore and install as "no explicit version" instead of failing with a version-parse exception. Other unparsable versions fail with a clear logged error.
- **Documentation claims corrected** - install instructions no longer assume Revela packages on NuGet.org (the tool, SDK, plugins and themes come from GitHub Release `.nupkg` files or the Full build's bundled `packages/` feed); `revela serve` is described as a static preview server without browser launch or live reload; Calendar is documented as an iCal availability calendar and Source.Calendar as an iCal feed downloader; the Compress README no longer claims compression runs in `generate all`; wrong plugin short names (`OneDrive`, `Lumina.Statistics`) and NuGet.org badges were removed.
- **Package registration integrity** - package installs and removals use the shared project configuration writer, preserving mixed-case keys and unrelated settings. Same-host updates serialize the complete read-through-reload operation, preventing parallel restore from losing registrations. Failed registration reports failure instead of installation success; extracted files remain available for recovery, and cancellation propagates through the install command.
- **Review data-integrity fixes** - OneDrive cleanup excludes linked descendants and rechecks deletion boundaries; interrupted downloads preserve existing files and timestamps. Configuration updates reject invalid replacements before persistence and retain unrelated global settings, including nested and mixed-case sections. Unix staging starts private and preserves existing source/project file modes.
- **Compression ownership** - independent gzip/Brotli downloads are no longer deleted or overwritten. A private ownership record in `.revela/compress/ownership.json` (outside the published output) tracks generated sidecars, including orphaned ones; changed or unowned targets cause explicit failures.
- **Dependency and SDK package contracts** - restore reads the writer's root package maps and active `theme.name`, matches exact package identities, and recognizes theme extensions. Embedded theme identities come from their assembly instead of display names. The SDK ships its source generator and is tested through an isolated NuGet consumer, including `pack --no-build`.
- **Unique viewer IDs and server cleanup** - injective context/anchor encoding distinguishes paths such as `a/b` and `a-b` and root versus `home`. Server disposal waits for active handlers; tests bind the actual listener before claiming a port. `config locations` reports local project paths and release smoke tests prove valid images survive obsolete-variant cleanup.
- **Theme file listing** - `theme files` loads packaged themes before resolving their files and returns a failure exit code for a missing theme. The release smoke test now requires bundled templates and assets before extraction and verifies the unknown-theme failure path.
- **Release dry-runs do not deploy the website** - automatic website deployment requires a successful tag-triggered Release workflow. A manually dispatched Release workflow builds, attests and signs artifacts without publishing a GitHub Release; intentionally dispatching Deploy Website still deploys content updates.
- **Image orientation and slug validation** - EXIF orientation is applied before metadata is stripped. Empty or colliding normalized slugs are rejected during scanning before output is written. Page progress includes dedicated photo pages without double-counting the index.
- **Calendar availability validation** - incomplete calendars, malformed component structure and unsupported booking forms are rejected before replacing availability data. Failed calendar generation reports failure while preserving the current page's existing JSON; a valid empty calendar remains supported.
- **Invalid local themes remain visible as errors** - diagnostics preserve the manifest path and underlying validation reason instead of silently falling back. Restore reports invalid installed themes and stops before installing dependencies.
- **Configuration and package robustness** - project configuration is replaced atomically, the base URL is written using its correct configuration key, and unavailable NuGet metadata resources are handled without a null-reference failure.
- **Lightbox focus restoration** - closing a dialog after switching to another image returns keyboard focus to the original gallery opener, including Firefox's deferred close-event behavior.
- **Release packaging tests** - build and pack symbol settings match CI; tool installation uses an isolated directory, checks the exact version and cleans up without modifying global tools.
- **Plural-named plugins and themes were missed by package-search type inference** — when a NuGet feed's search API does not return `PackageTypes`, Revela infers the type from the package ID. The heuristic only matched the singular segments `.Plugin.` / `.Theme.`, so the official plural-named packages (`Spectara.Revela.Plugins.*`, `Spectara.Revela.Themes.*`) were not classified and could be filtered out of `revela plugin search` / `revela theme search` results. `PackageSearchService.InferPackageTypes` now recognizes both the plural (`.Plugins.` / `.Themes.`) and singular (`.Plugin.` / `.Theme.`) forms. Authoritative typing still comes from the `<PackageType>` marker in the `.nuspec` at install time; this only affects pre-install search classification.
- **`generate images` crashed on a non-interactive console** — the images step rendered progress via Spectre's low-level `AnsiConsole.Live()` primitive, which unconditionally hides the terminal cursor. With redirected output or no TTY (CI, Docker, `revela generate all > log.txt`, piped output) this threw `IOException: The handle is invalid` and aborted the whole pipeline. Unlike `Status()`/`Progress()`, `Live()` has no built-in non-interactive fallback, so `ImagesCommand` now gates it on the shared `IConsoleCapabilities.CanRenderLive` check and runs without the live display when the console can't render it.
- **Inlined-parent menu entries dispatched to the wrong command** — clicking an inlined subcommand in the interactive main menu (e.g. `Plugins` under `Info`) built the args path from the leaf name only (`["plugins"]`) instead of the absolute path (`["info","plugins"]`), producing an `Unrecognized command or argument` error from System.CommandLine. The top-level menu now routes `Navigate`/`Execute` selections through the same dispatcher as nested menus, honoring `MenuChoice.CommandPathOverride`. ([#23](https://github.com/Spectara/Revela/issues/23))
- **A new manifest format re-encoded every photo** - the processing state lived in the scan manifest, so discarding an outdated manifest also discarded the record of which variants were current, and the next build re-encoded the whole library (about two hours for ~1200 AVIF photos on a small server) although nothing about the images had changed. The state now survives manifest changes.

### Security

- **Clean commands stay inside the project** - `clean statistics` and `clean calendar` followed symbolic links and junctions in their data folder and could delete files elsewhere on disk. All derived-file deletion now goes through one helper that never follows links.
- **OneDrive downloads only from Microsoft hosts** - download, paging and redirect links returned by OneDrive are only followed over HTTPS to OneDrive (including the personal-OneDrive download host `my.microsoftpersonalcontent.com`), SharePoint and Graph hosts (at most 5 redirects, no automatic redirects), and the share token never leaves its original host.
- **Destructive-path guards** - `clean output`, `clean all` and `clean images` refuse to run, and delete nothing, when the configured output is a filesystem root, the home directory, the project or source directory, or contains one of them. `theme extract --force` only replaces a folder strictly inside `themes/`, and `plugin uninstall` only deletes a valid package ID's folder strictly inside the plugins directory. Symbolic links and junctions below those roots are refused.
- **Official package index and setup wizard trust** - `packages refresh` and the setup wizard now accept only `Spectara.Revela.*` package IDs (case-insensitive); remote search results must also be `verified` by nuget.org, while bundled and configured local folders are trusted by prefix. Look-alike IDs from the nuget.org full-text search (e.g. `Evil.Spectara.Revela.*`) can no longer enter the index, the "Full" install or the auto-installed core plugins. Package titles, versions and descriptions are escaped in console output.
- **Package install hardening** - package IDs are validated with NuGet's `PackageIdValidator` before they are used in install and extraction paths (including IDs read from `.nuspec`), preventing extraction outside the plugin directory. Plain `http://` package sources and package URLs are rejected (loopback `http://` stays allowed). Without an explicit version, prerelease packages are only selected when the running host is a prerelease build.
- **Pinned CI actions** - GitHub Actions workflows pin every third-party action to a full commit SHA (tag kept as a comment, kept current by Dependabot) and no checkout persists its credentials. `sigstore/cosign-installer` now references the existing `v4.1.2` release; the previous `v4` reference does not exist upstream.
- **Calendar-source transport and output hardening** - HTTP(S) destinations are validated on each redirect; HTTPS downgrades are rejected and downloads have a deadline covering the response body. Downloads replace their destination only after successful completion. Output paths are preflighted against the source directory, existing reparse points and overlapping feed destinations. URL credentials are omitted from logs and user-facing errors; default HTTP-client URL logging, automatic redirects and cookies are disabled. DNS rebinding protection, a download byte quota and transactional updates across multiple feeds are not provided.
- **HTML metadata escaping** - Lumina escapes dynamic text and attributes, including titles, navigation and image metadata. Authored Markdown HTML and `site.copyright` remain trusted HTML, not sanitized input.
- **Security guidance** - added a private vulnerability-reporting route and clarified the trust model, configuration-file protection and EXIF/GPS removal from published image variants.

### Dependencies

- Updated the .NET SDK baseline to `10.0.400` and Microsoft.Extensions packages to `10.0.11` (Http.Resilience `10.9.0`).
- Updated Scriban to `7.5.0`, including output-budget reset, rendering-performance and built-in function fixes (`string.truncatewords`, `date.parse`, `array.sort` with mixed number types). Revela continues disabling the output limit for trusted templates; a regression test covers complete large-page output followed by a small page.
- Updated MSTest and MSTest.Analyzers to `4.4.0`, with Microsoft.Testing.Platform execution, TRX reporting and Microsoft Code Coverage verified locally.
- Updated other centrally managed dependencies, including System.CommandLine `2.0.11`, Spectre.Console `0.57.2`, Markdig `1.3.2`, NetVips `3.2.0`, NetVips.Native `8.18.7` (libvips 8.18.7 with hardened TIFF, JPEG 2000, PDF and EXIF parsing), NuGet packages `7.9.0`, and NSubstitute `6.2.0`.
- Added Microsoft.CodeAnalysis.PublicApiAnalyzers `5.6.0` (build-time only, not a dependency of the SDK package) to track the public SDK surface.

## [0.0.1-beta.20] - 2026-05-06

### Fixed

- **Silent HTML truncation on large galleries** — Scriban's `TemplateContext.LimitToString` defaults to 1 MiB and silently truncates rendered output with `...` when exceeded. Galleries with ~150+ images and full responsive image markup (3 formats × ~10 srcset sizes) easily exceed this limit, producing pages that ended mid-document with no error. The template engine now sets `LimitToString = 0` per Scriban's official safe-runtime guidance for trusted templates, and wires `RenderRuntimeException` to the logger so future Scriban runtime errors surface instead of being swallowed.

### Changed

- **`RenderService` warns on truncated HTML output** — a sanity check now logs a warning when a rendered page does not end with `</html>`, catching any future regression regardless of source.


## [0.0.1-beta.19] - 2026-05-04

### Removed

- **Multi-project / standalone-mode feature** — the `projects/`-folder convention, `--project` argument, `revela projects list/create/delete` commands, and interactive folder-picker on startup are gone. Revela now follows the convention of every other static site generator: **the current working directory is the project**. Multiple sites? Use multiple folders. ~1,640 lines of production code removed; no tests affected. ([#67](https://github.com/Spectara/Revela/issues/67))

### Changed

- **`Cli.Embedded` no longer shows the setup wizard menu entry** — the wizard is provided by the Full release only (it manages NuGet packages, which Embedded doesn't have). The menu now hides the entry automatically when no `ISetupWizard` is registered.
- **JSON serialization migrated to source-generated contexts** — `Core` and `Features` now use `JsonSerializerContext`s for `revela.json`, `.cache/manifest.json`, plugin `.meta.json` files, and theme manifests. Eliminates the IL2026 trim warnings and prepares the codebase for AOT/trimmed publishing. ([#45](https://github.com/Spectara/Revela/issues/45))
- **`CreatePageCommand` no longer uses reflection** — replaced `MakeGenericType` / `Activator.CreateInstance` / `MakeGenericMethod` with an explicit `string`/`int`/`bool` type-switch. Removes the codebase's only IL2060 trim warning and prevents a runtime crash under `PublishTrimmed`. ([#46](https://github.com/Spectara/Revela/issues/46))
- **Documentation simplified** — `docs/getting-started/getting-started-{en,de}.md` and `docs/getting-started/cli-reference.md` updated for the new "site = CWD" model. The "Working with multiple projects" section was replaced by a short note on using multiple folders.

### Fixed

- **`sitemap.xml` no longer contains fake `https://example.com` URLs** — `RenderProjectSettings.BaseUrl` is now `string?`, so the existing `is not null` gate at the sitemap site actually works. Without `baseUrl` configured, the sitemap is now correctly skipped (as the existing `LogSitemapSkipped` info message already promised).
- **`theme extract` and `theme info` work in standalone builds** — these read-only commands no longer skip package loading, so bundled themes (e.g. Lumina) are visible to them. ([#33](https://github.com/Spectara/Revela/issues/33))

## [0.0.1-beta.18] - 2026-05-02

### Security

- **Path traversal hardening in dev server** — `revela serve` now uses `Path.GetRelativePath` to validate request paths, rejecting sibling directories that share a name prefix with the configured root (previously a naive `StartsWith` check could be bypassed). 7 new unit tests cover the vector. ([#53](https://github.com/Spectara/Revela/issues/53))
- **SSRF guardrails for source plugins** — New `Spectara.Revela.Sdk.Validation.UrlSafety` helper validates outbound URLs before HTTP requests. Rejects loopback, RFC 1918 private, RFC 6598 CGN, link-local (incl. cloud metadata IP `169.254.169.254`), IPv6 link-local/site-local/ULA, multicast, and IPv4-mapped loopback. Now used by Source.Calendar (iCal feeds) and Source.OneDrive (share URLs). 40 new unit tests. Plugin authors building source plugins should adopt this — see [`docs/httpclient-pattern.md`](docs/httpclient-pattern.md#url-validation-ssrf-prevention). ([#58](https://github.com/Spectara/Revela/issues/58))
- **Sensitive URLs no longer logged at Information level** — OneDrive share URLs (which contain account-scoped resource IDs) and iCal feed URLs (which often carry auth tokens in query strings) are now logged at Debug. iCal logs the host at Information for diagnostics. ([#57](https://github.com/Spectara/Revela/issues/57))
- **Markup escaping for user input** — All `Spectre.Console` `MarkupLine` calls now wrap user-controlled strings (package IDs, theme names, project paths, file paths, exception messages) in `Markup.Escape` to prevent display corruption. ([#61](https://github.com/Spectara/Revela/issues/61))

### Documentation

- **New `docs/security-model.md`** — comprehensive threat model: trust assumptions, what Revela protects against, what it explicitly does NOT (raw HTML in markdown, EXIF GPS, third-party theme review), plugin trust model, and upgrade paths.
- **`MarkdownService` trust model documented** — Inline XML doc explains why `.DisableHtml()` is deliberately not called (Markdig itself states it's not a sanitizer; same trust model as Jekyll, Eleventy, MkDocs, Astro, Zola). ([#60](https://github.com/Spectara/Revela/issues/60))
- **Plugin trust model documented** — Same model as `dotnet tool install`: trust at install time, no hash-pinning between install and load. Explains why author-signing isn't pursued (NuGet certificate lock-in via NU3038/NU3018). Documents existing free verification paths (`dotnet nuget verify` for nuget.org, `gh attestation verify` for GitHub releases). ([#55](https://github.com/Spectara/Revela/issues/55))
- **`docs/plugin-development.md`, `docs/httpclient-pattern.md`, `.github/copilot-instructions.md`** updated with `TryAddTransient` (was `AddTransient`) and `UrlSafety` guidance for plugin authors.

### Changed

- **Genuinely-async file IO** — `NavigationBuilder.BuildAsync` is now actually async (was wrapping sync code in `Task.FromResult`); `RenderService.LoadConfigurationAsync`/`LoadSiteJsonAsync`, `ThemeService.UpdateThemeNameAsync`, and `ThemeExtractCommand.UpdateThemeNameAsync`/`PromptForThemeSelectionAsync` use async file IO with `CancellationToken` plumbing. ([#56](https://github.com/Spectara/Revela/issues/56), [#59](https://github.com/Spectara/Revela/issues/59))
- **Plugin command registration uses `TryAddTransient`** — Serve, Source.OneDrive, and Source.Calendar plugins now register commands idempotently. ([#54](https://github.com/Spectara/Revela/issues/54))
- **OneDrive URL validation tightened** — Host equality check (`uri.Host == "1drv.ms"`) replaces substring match (`url.Contains("1drv.ms")`), which previously accepted `https://attacker.com/?fake=1drv.ms`.

### Fixed

- **OneDrive wizard crash on first project setup** — running the new-project wizard with the OneDrive source plugin installed but not yet configured threw an unhandled exception instead of prompting for the share URL. The wizard now correctly detects the empty configuration and walks you through setting it up.
- **Plugin test projects build again** — `InternalsVisibleTo` mismatches in Compress and Serve `AssemblyInfo.cs` files were silently breaking ~163 tests; stale `Microsoft.Extensions.Telemetry.Abstractions` reference (NU1010) in Compress and Statistics test csprojs; 16 `StatisticsAggregator` constructor calls updated for new `TimeProvider` parameter; obsolete `CleanCompressCommand.Order` test removed.

### Removed

- **Dead `TestDataHelper` infrastructure** — referenced a non-existent `test-data/` directory and was unused. Real test infrastructure lives in `tests/Shared/Fixtures/`.

### Build

- Bumped MSTest from 4.2.1 to 4.2.2 (patch).

## [0.0.1-beta.17] - 2026-03-15

### Added
- **Cover Image**: New `cover` frontmatter field for gallery/page cover images
  - Path resolution identical to Markdown content images (gallery-local → `_images/` → exact match)
  - Available in templates as `{{ gallery.cover_image }}` (full Image object with url, sizes, width, height)
  - Example: `cover = "panorama/panorama.jpg"`
- **`find_image` Template Function**: Resolve any image from the project in templates
  - Same 3-step lookup as Markdown content images
  - Returns full Image object: `{{ find_image "logo.jpg" }}` → url, sizes, width, height
  - Returns `null` if image not found
- **Content Image Template**: Markdown body images (`![alt](path)`) now rendered via
  Scriban template `Partials/ContentImage.revela` instead of hardcoded C#
  - Every theme must include this template (no fallback)
  - Themes can customize for lightbox, styling, etc.
  - Template variables: `image`, `alt`, `classes`, `image_basepath`, `image_formats`
- **Sitemap Generation**: Automatic `sitemap.xml` during `generate pages`
  - Requires `baseUrl` in project.json (`"project": { "baseUrl": "https://..." }`)
  - Includes all pages with `<lastmod>` (gallery date or build date)
  - Skipped with info log when `baseUrl` is not configured

### Changed
- **Custom Templates**: Now receive `{{ images }}` array (previously empty for custom templates)
- **Content Image Rendering**: Removed ~80 lines of C# HTML generation code, replaced by
  theme-owned Scriban template

### Fixed
- **Body Duplication**: Fixed duplicate body text on pages with custom templates
  (e.g., Calendar plugin). Removed redundant pre-rendering step that caused
  `{{ gallery.body }}` and `{{ page_content }}` to both contain the same content
- **Website**: Showcase screenshot too small due to overly broad CSS selector
  targeting all images in hero section

## [0.0.1-beta.16] - 2026-03-13

### Added
- **CLI: `--project/-p` path support**: Use `-p path/to/project` to specify a project directory
  without `cd`. Works in both Tool Mode (paths) and Standalone Mode (names or paths)
- **Statistics: Photo Activity Heatmap**: Calendar-style visualization showing when photos
  were taken, with color-coded intensity per day
- **SDK: `AddPluginConfig<T>()`**: Simplified one-line plugin configuration registration
  with validation and hot-reload support
- **Navigation: Container nodes**: New `container = true` frontmatter property for
  navigation-only nodes that group child pages without their own content
- **Website**: FAQ page, Docs overview page, Showcase page, glassmorphism redesign with
  neon logo, demo video on homepage

### Changed
- **Statistics Plugin**: Complete overhaul with pure-CSS dashboard (no JavaScript),
  restructured charts and layout
- **Plugin System**: Simplified `IPlugin` interface using default interface methods —
  `ConfigureConfiguration` and `GetCommands` are now optional with sensible defaults
- **Plugin Architecture**: Extracted `PluginManager` into focused service classes,
  extracted `IGlobalConfigManager` interface
- **Theme System**: Simplified with shared abstractions, modernized Lumina CSS with
  nesting and custom properties
- **Namespaces**: Unified conventions via `Directory.Build.props` — automatic
  `Spectara.Revela.*` prefix for all projects
- **Project Layout**: Renamed plugin/theme folders and namespaces for consistency
- **Code Quality**: Comprehensive code reviews across CLI, Serve, OneDrive, Lumina,
  and Statistics — restricted type visibility, extracted helpers, reduced duplication
- **Single-file bundle**: Enabled Brotli compression for smaller executable
- **Code Coverage**: Migrated from coverlet.collector to Microsoft Code Coverage

### Fixed
- **Linux Compatibility**: Forward slashes in NuGet `PackagePath`, case-sensitive
  `Build/` → `build/` rename, lowercase slugs in test assertions
- **Statistics**: Bar charts not rendering data, scoped CSS selectors to main content
- **Theme**: Nav scrollbar hidden behind sticky header
- **Build**: Plugins/themes now built in Release mode for pack step
- **Website**: Duplicate FAQ/Docs navigation entries, broken links, container labels
  clickable in sidebar

### Dependencies
- Microsoft.Extensions.* 10.0.3 → 10.0.5
- Microsoft.Extensions.Http.Resilience 10.3.0 → 10.4.0
- System.CommandLine 2.0.3 → 2.0.5
- Scriban 6.5.2 → 6.5.7
- Markdig 0.45.0 → 1.1.1

### Testing
- Full E2E pipeline integration tests (scan → render → images)
- Nested galleries and incremental build tests
- NetVips-based `TestImageGenerator` for real JPEG creation in tests
- `ConfigService` and `ManifestService` integration tests
- Improved SDK test coverage toward 100%
- Restructured test projects with shared infrastructure

## [0.0.1-beta.15] - 2026-02-12

### Added
- **Content Images**: Markdig extension for responsive images in Markdown body content
  - Transform `![alt](path)` into `<picture>` elements with AVIF/WebP/JPG srcset
  - 3-step image resolution: gallery-local → `_images/` shared → exact match
  - LQIP placeholder support via `--lqip` CSS custom property
  - GenericAttributes support: `{.class}` syntax passes CSS classes to `<picture>`
- **Shared Images**: `_images/` folder included as hidden node in manifest tree
  - Images available for content references across all galleries
  - Subdirectories supported (e.g., `_images/screenshots/`)
- **Browser Mockup CSS**: Simulated browser chrome for screenshots on website
  - Titlebar with traffic light dots (red/yellow/green)
  - Uses CSS variables for dark/light mode compatibility
- **Showcase Section**: "See it in action" section on revela.website homepage

### Changed
- **Website CSS**: Convert website.css to native CSS nesting
  - Nested `@media`, `&::before`, `&:hover`, `&.active` selectors
  - Reduced repetition, improved readability
- **Lumina Theme**: Add `.content-image` and `.breakout` CSS classes

### Fixed
- **Documentation**: Correct false "any name" claim for `_images/` folder
- **Website**: Remove unnecessary local main.css theme override

## [0.0.1-beta.14] - 2026-02-12

### Added
- **LQIP Placeholders**: CSS-only low-quality image placeholders
  - 20-bit integer encoding (~7 bytes per image)
  - CSS-only decoding using `calc()`, `mod()`, `pow()` - no JavaScript needed
  - 3×2 brightness grid with grayscale cells
  - Dual-layer blend modes (hard-light + overlay) for smooth appearance
  - Average color calculation in Oklab color space
  - Configurable via `generate.images.placeholder` in project.json
- **BenchmarkDotNet Benchmarks**: Image processing performance benchmarks
  - ResizeStrategyBenchmark: StarFromOriginal vs ThumbnailPerSize vs ThumbnailThenResize
  - FormatSequentialBenchmark: all-formats-per-image vs format-sequential processing
  - New `benchmarks/` folder with dedicated configuration
- **Documentation**: Complete plugin documentation section on website
  - Plugin overview with install/manage/uninstall commands
  - Statistics plugin: EXIF analysis, configuration, CLI reference
  - Serve plugin: port configuration, verbose mode, workflow
  - Source.OneDrive plugin: setup, sync commands, environment variables
- **Documentation**: Comprehensive User Journey guide (17 phases)
- **Tests**: ScanCachingTests for cache hit/miss conditions
- **Tests**: ManifestServiceTests for config hash computation

### Changed
- **Image Processing**: Switch from `Resize()` to `ThumbnailImage()` for correct alpha channel handling
  - Based on libvips maintainer recommendation (libvips/libvips#4588)
  - Properly handles alpha premultiplication for transparent PNGs
- **Image Processing**: "Star from Original" strategy - load once, resize all sizes
  - 13% faster than previous shrink-on-load per size approach
  - Remove unnecessary `CopyMemory()` call
- **AVIF Threading**: Optimal (CPU/2) × (CPU/2) threading strategy
  - Workers = ProcessorCount/2, NetVips.Concurrency = ProcessorCount/2
  - ~50% fewer threads with similar performance, prevents system freeze
- **Change Detection**: Replace hash-based detection with LastModified + FileSize
  - Much faster: no SHA256 computation for unchanged files
  - Scan metadata caching: skip NetVips reads for unchanged source files
  - ScanConfigHash invalidates cache when placeholder/minDimensions change
  - FormatQualities tracking: automatic regeneration when quality changes
- **Progress Display**: Dynamic legend with format-specific colors
  - JPG=green, WebP=blue, AVIF=magenta, PNG=cyan
  - Only shows configured formats
- **Image Sizes**: Updated defaults optimized for High-DPI displays
  - `[160, 320, 480, 640, 720, 960, 1280, 1440, 1920, 2560]`
- **Manifest Schema**: Simplified change tracking
  - ImageContent: Replace Hash+ProcessedAt with LastModified
  - ManifestMeta: Add ScanConfigHash and FormatQualities
  - GalleryContent: Remove Hash (moved to MarkdownContent only)
- **Dependencies**: Major package updates
  - .NET SDK 10.0.102 → 10.0.103
  - Microsoft.Extensions.* 10.0.2 → 10.0.3
  - Microsoft.Extensions.Http.Resilience 10.2.0 → 10.3.0
  - System.CommandLine 2.0.2 → 2.0.3
  - Markdig 0.44.0 → 0.45.0
  - NuGet.* 7.0.1 → 7.3.0
  - MSTest 4.0.2 → 4.1.0
  - Remove unused Hosting.Abstractions, Configuration.CommandLine packages

### Fixed
- **CA1873**: Add `IsEnabled()` guards for 15 logging performance warnings
- **CA1508**: Fix false positives in ScanCachingTests

## [0.0.1-beta.13] - 2026-01-12

### Added
- **Clean Images Command**: Intelligently remove unused image files
  - Detects orphaned folders (deleted source images)
  - Detects unused sizes (removed from theme config)
  - Detects unused formats (disabled in project config)
  - `--dry-run` option to preview without deleting
  - Safety check: requires valid manifest to prevent accidental deletion
- **Incremental Image Generation**: Only generate missing variants
  - Adding a new format only generates that format (existing files kept)
  - Adding a new size only generates that size
  - Progress display shows green ■ (new) vs gray ■ (skipped)
  - Processing order: largest sizes first for smoother progress display
- **Compress**: Static compression plugin (Gzip/Brotli)
- **Setup Wizard**: Full/Custom installation modes
- **Documentation**: New "Image Processing" page on website
- **Documentation**: Number prefix sorting for galleries (e.g., `01 Weddings`, `02 Portraits`)

### Fixed
- **NavigationBuilder**: URL slugs now correctly strip number prefixes (was including `01-` in URLs)
- **Documentation**: Fixed incorrect JSON format examples (`formats` wrapper removed)
- **Documentation**: Plugin naming consistency (`Source.OneDrive` instead of `OneDrive`)
- **CI/CD**: Added missing Compress to all workflows and scripts

## [0.0.1-beta.12] - 2026-01-12

### Added
- **Static Files**: New `_static/` folder support for custom assets (CNAME, .nojekyll, favicon)
- **Favicon Partial**: Configurable favicon via `site.favicon` and theme partial
- **HeaderNavigation Partial**: Extracted from Layout for easier customization
- **NavigationItem.Current**: Property for active page detection in navigation
- **robots.txt**: Added to revela-website sample
- **CI/CD**: Automatic website deployment after release workflow

### Changed
- **Website Styling**: Complete color palette overhaul
  - Purple accent (263°) for links, buttons, active states
  - Pink accent-light (309°) for hover states
  - Separate light/dark mode gradients (logo-inspired)
  - Dark code blocks with Prism.js syntax highlighting
  - Consistent navigation hover colors across all sections
- **Documentation**: Updated CLI reference and plugin command names

### Fixed
- **Website**: Table styling in docs-content, duplicate H1 removal
- **Docs Navigation**: Proper active state and current page detection

## [0.0.1-beta.10] - 2026-01-07

### Fixed
- **Serve Plugin**: Prevent ObjectDisposedException when port is in use
  - Stop() now checks isRunning flag before calling HttpListener.Stop()
  - Dispose() catches ObjectDisposedException during Close()
- **Template Rendering**: Fix double `<section class="page-content">` wrapper on text pages
  - Pre-rendering now only applies to custom templates with data sources
  - Standard body templates (page, gallery) no longer get double-wrapped
- **Create Page**: Allow empty path input for source root pages
  - Pressing Enter without input creates page directly in source/

### Changed
- **Package Index**: packages.json now stored directly in ConfigDirectory
  - No separate cache/ folder in standalone root anymore
  - More consistent structure alongside revela.json
- **Path Constants**: Replace all hardcoded paths with ProjectPaths.* constants
  - source, output, .cache, themes centralized in Sdk/ProjectPaths.cs
  - Better maintainability and consistency
- **Config Menu**: Move sorting command to Project group
  - Now appears alongside project, theme, image, site commands

## [0.0.1-beta.8] - 2026-01-04

### Added
- **Create Page Command**: Extended page templates with interactive mode
  - `create page gallery`: New options --sort, --hidden, --slug
  - `create page text`: New template for text-only pages (About, Contact)
  - Interactive wizard when path argument is missing
  - DefaultBody property for starter content
- **Theme Customization**: Local theme variables via theme/theme.json
- **Documentation**: Theme customization guide (DE/EN), pages documentation (DE/EN)

### Changed
- **Standalone Mode**: Setup wizard now appears BEFORE project selection
- **Getting-Started Guides**: Focus on interactive menu mode
- **UX**: Base URL prompt with helpful description
- **Template System**: Unified theme/extension structure with implicit template prefixes
- **Generate Pipeline**: Unified IGenerateStep interface
- **Config System**: Fixed IConfiguration array-merge problem

### Fixed
- Statistics rendering with implicit template prefix system
- Path handling: Pages are created relative to source/
- Option constructor for properties without short alias

## [0.0.1-beta.7] - 2025-12-29

### Changed
- Documentation: Comprehensive revision and asset restructuring
- CI/CD: Fix duplicate SHA256SUMS uploads in release workflow

## [0.0.1-beta.6] - 2025-12-29

### Added
- **Setup Wizard**: Interactive assistant for new projects
- **Packages Command**: Package index with NuGet packageTypes support
- **Serve**: Local HTTP server for site preview
- **Spectara.Revela.Sdk**: Separate SDK package for plugin development
- Unified command registration with CommandDescriptor
- Context-aware interactive menu
- DevContainer debug configurations (Local/Container)

### Changed
- **CLI Restructuring**: New commands `create`, `init`, `config`
- **Config System**: Unified global config with `revela.json`
- **Theme-based Configuration**: ThemeConfig system
- **IOptions Pattern**: Hierarchical config merging
- Simplified plugin directory structure (removed CWD and global options)
- Consolidated plugin configuration in project.json
- Interactive mode UX improvements
- Revised release pipeline and standardized NuGet metadata

### Fixed
- Cross-platform path handling in NuGetSourceManagerTests
- Added missing Packages Command files to Git

## [0.0.1-beta.5] - 2025-12-21

### Added
- **NuGet Plugin System**: Full NuGet package support (instead of ZIP)
- **plugin.meta.json**: Automatic creation with package metadata
- **Restore Command**: NuGet-based plugin restore with parallelization
- **NuGet Source Management**: add/remove/list commands for NuGet sources
- **Multi-Source Discovery**: --source parameter for plugin installation
- **GitHub Workflows**: 3-stage NuGet release process
- **.NET Global Tool**: CLI as installable dotnet tool
- Dedicated README for each plugin and theme
- Provenance attestations and keyless signatures

### Changed
- Switched plugin installation from ZIP to NuGet
- Updated CI workflow for MSTest v4 Testing Platform
- Added HttpClient parameter to PluginManager (Typed HttpClient Pattern)
- Single-file publish compatibility for plugin system
- Comprehensive documentation updates

### Fixed
- Embedded resource loading for theme assets
- Skip plugin loading for plugin management commands
- Added --yes flag for plugin uninstall

## [0.0.1-beta.4] - 2025-12-15

### Added
- **Template/Asset Resolver System**: Theme files command
- **FileHashService**: Service for file hashing
- CancellationToken propagation through all CLI commands
- Interactive mode with menu-driven interface

### Changed
- Improved image caching (moved hash to processing phase)
- Optimized logging defaults

### Fixed
- Emojis durch ASCII ersetzt für Terminal-Kompatibilität
- Plugin Name Prefix korrigiert und Uninstall Cleanup verbessert
- Using Directives aufgeräumt und Data Source Loading verbessert
- Cancellation + Exit Codes für Generate Pipeline

## [0.0.1-beta.3] - 2025-12-14

### Added
- Test Infrastructure: SharedTestDataHelper und MockHttpMessageHandler
- Statistics.Tests: Unit Tests für StatisticsAggregator
- TestData Factory für konsistente Test-Daten
- IntegrationTests Placeholder-Struktur

### Changed
- Tests nutzen jetzt shared Shared-Projekt für gemeinsame Test-Utilities
- Alle Test-Projekte referenzieren nun das Shared-Projekt

### Fixed
- Test-Projekt Konfiguration für MSTest v4 vereinheitlicht

## [0.0.1-beta.2] - 2025-12-13

### Added
- Deutsche Anleitung für Fotografen ([docs/getting-started-de.md](docs/getting-started-de.md))
- Theme Extension Support mit CSS-Loading für Plugins
- Statistics-Plugin Styling für Lumina
- Data Sources und Custom Templates für Frontmatter
- Statistics für erweiterte Galerie-Statistiken
- Lumina.Statistics als Theme-Erweiterung

### Changed
- Theme.Expose umbenannt zu Lumina
- Migration von .sln zu .slnx Format (Visual Studio 2022 17.10+)
- Code Quality Verbesserungen und Cleanup

### Fixed
- Statistics: Verbessertes Sorting und Template-Anzeige

## [0.0.1-beta.1] - 2025-12-10

### Added
- Initiales Release
- CLI mit System.CommandLine 2.0
- Image Processing mit NetVips (AVIF, WebP, JPG)
- Scriban Template Engine
- Plugin System (NuGet-basiert)
- Lumina (Standard-Theme)
- Source.OneDrive (OneDrive Shared Folder Support)
- Commands: generate, init, clean, theme, plugins, restore

[Unreleased]: https://github.com/spectara/revela/compare/v0.0.1-beta.24...HEAD
[0.0.1-beta.24]: https://github.com/spectara/revela/compare/v0.0.1-beta.23...v0.0.1-beta.24
[0.0.1-beta.23]: https://github.com/spectara/revela/compare/v0.0.1-beta.22...v0.0.1-beta.23
[0.0.1-beta.22]: https://github.com/spectara/revela/compare/v0.0.1-beta.21...v0.0.1-beta.22
[0.0.1-beta.21]: https://github.com/spectara/revela/compare/v0.0.1-beta.20...v0.0.1-beta.21
[0.0.1-beta.20]: https://github.com/spectara/revela/compare/v0.0.1-beta.19...v0.0.1-beta.20
[0.0.1-beta.19]: https://github.com/spectara/revela/compare/v0.0.1-beta.18...v0.0.1-beta.19
[0.0.1-beta.18]: https://github.com/spectara/revela/compare/v0.0.1-beta.17...v0.0.1-beta.18
[0.0.1-beta.17]: https://github.com/spectara/revela/compare/v0.0.1-beta.16...v0.0.1-beta.17
[0.0.1-beta.16]: https://github.com/spectara/revela/compare/v0.0.1-beta.15...v0.0.1-beta.16
[0.0.1-beta.15]: https://github.com/spectara/revela/compare/v0.0.1-beta.14...v0.0.1-beta.15
[0.0.1-beta.14]: https://github.com/spectara/revela/compare/v0.0.1-beta.13...v0.0.1-beta.14
[0.0.1-beta.13]: https://github.com/spectara/revela/compare/v0.0.1-beta.12...v0.0.1-beta.13
[0.0.1-beta.12]: https://github.com/spectara/revela/compare/v0.0.1-beta.10...v0.0.1-beta.12
[0.0.1-beta.10]: https://github.com/spectara/revela/compare/v0.0.1-beta.8...v0.0.1-beta.10
[0.0.1-beta.8]: https://github.com/spectara/revela/compare/v0.0.1-beta.7...v0.0.1-beta.8
[0.0.1-beta.7]: https://github.com/spectara/revela/compare/v0.0.1-beta.6...v0.0.1-beta.7
[0.0.1-beta.6]: https://github.com/spectara/revela/compare/v0.0.1-beta.5...v0.0.1-beta.6
[0.0.1-beta.5]: https://github.com/spectara/revela/compare/v0.0.1-beta.4...v0.0.1-beta.5
[0.0.1-beta.4]: https://github.com/spectara/revela/compare/v0.0.1-beta.3...v0.0.1-beta.4
[0.0.1-beta.3]: https://github.com/spectara/revela/compare/v0.0.1-beta.2...v0.0.1-beta.3
[0.0.1-beta.2]: https://github.com/spectara/revela/compare/v0.0.1-beta.1...v0.0.1-beta.2
[0.0.1-beta.1]: https://github.com/spectara/revela/releases/tag/v0.0.1-beta.1
