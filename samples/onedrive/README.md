# OneDrive Sample Project

This sample demonstrates the Source.OneDrive plugin with a public, read-only
OneDrive share.

## Configuration

The plugin is configured in `project.json`, not in a separate file below
`plugins/`:

```json
{
  "plugins": {
    "oneDrive": {
      "shareUrl": "https://1drv.ms/f/...",
      "defaultConcurrency": 8
    }
  }
}
```

The section and field casing above are significant. Supported optional fields
are `defaultConcurrency`, `includePatterns` and `excludePatterns`.

For a single run, override the share URL with
`SPECTARA__REVELA__PLUGINS__ONEDRIVE__SHAREURL=...`.

`site.json` contains the site's title, description, author and copyright.

## Sync and Generate

With an installed Revela edition:

```powershell
Push-Location samples/onedrive
revela source onedrive sync
revela generate all
Pop-Location
```

From this repository, use the embedded host because it links Source.OneDrive:

```powershell
Push-Location samples/onedrive
dotnet run --project ../../src/Cli.Embedded -- source onedrive sync
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

The sync command downloads new or changed files into `source/`. Useful preview
commands are:

```bash
revela source onedrive sync --dry-run
revela source onedrive sync --dry-run --show-files
```

Run `revela source onedrive sync --clean --yes` only when you intend to remove
local image and Markdown files that are no longer present in the share.

## `_index.revela` Front Matter

Page and gallery metadata uses `_index.revela` with TOML front matter:

```toml
+++
title = "Fireworks"
slug = "fireworks"
description = "New Year's Eve celebrations"
+++

Optional page body in Markdown.
```

| Field | Description |
|-------|-------------|
| `title` | Display name and navigation label |
| `slug` | Overrides the final URL segment |
| `description` | Description used for display and SEO |
| `hidden` | Hides the page from navigation without preventing generation |
| `container` | Navigation grouping only; no page body is rendered |

## Representative Layout

The remote share controls the complete downloaded tree. A synced project can
have a layout like this:

```text
onedrive/
├── project.json
├── site.json
├── source/
│   ├── _index.revela
│   ├── 01 Events/
│   │   ├── Fireworks/
│   │   │   └── _index.revela
│   │   └── Racing/
│   │       └── _index.revela
│   └── 03 Pages/
│       ├── About/
│       │   └── _index.revela
│       └── Statistics/
│           └── _index.revela
└── output/
```

`source/` is ignored by `samples/onedrive/.gitignore`, while `output/` and
Revela's `.revela/` data are ignored by the repository-level `.gitignore`.

The share URL in `project.json` is public and read-only. PR CI does not run this
network-dependent sample. The opt-in
[`test-release.ps1 -IncludeOneDrive`](../../docs/development.md#test-a-local-build)
syncs the share into a fresh project, checks that it downloaded nonempty files,
and verifies the generated home page, theme CSS and image variants. For more
about sync and configuration, see the product website's
[OneDrive Source documentation](https://revela.website/docs/plugins/source-onedrive/).
