# Revela Website

Source project for [revela.website](https://revela.website), the product website
and documentation catalog.

This is not a typical photography portfolio. It demonstrates page-heavy content,
documentation navigation and local overrides for the built-in Lumina theme.

## Theme Customization Example

Files below `themes/Lumina/` take priority over the corresponding files in the
built-in theme:

```text
themes/Lumina/
├── Assets/
│   ├── website.css
│   ├── prism.css
│   └── prism.js
├── Body/
│   ├── home.revela
│   ├── docs.revela
│   └── Page.revela
└── Partials/
    ├── Favicon.revela
    ├── HeaderNavigation.revela
    ├── Navigation.revela
    └── PrimaryLinks.revela
```

The custom `home.revela` and `docs.revela` bodies define landing-page and
documentation layouts. The partials customize navigation and favicon output.
`site.json` scopes the Prism assets to documentation pages. The rest of Lumina
still comes from the built-in theme, so no fork is required.

## Generate Locally

```powershell
Push-Location samples/revela-website
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

The checked-in docs and screenshots are sufficient for local generation. The
optional homepage photo strip is synced from OneDrive only during deployment
and is excluded from Git.

## Verification and Deployment

[sample-validation.yml](../../.github/workflows/sample-validation.yml) runs on
sample changes. It builds `Cli.Embedded` once, generates a temporary copy of the
website and checks pages, local links, images, assets, `CNAME` and `.nojekyll`.

[deploy-website.yml](../../.github/workflows/deploy-website.yml) uses an explicit
published release tag. It replaces download placeholders, syncs the optional
homepage photos, generates the site and runs the same output checks before
uploading the GitHub Pages artifact.
