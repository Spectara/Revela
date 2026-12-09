# Showcase Sample

This sample demonstrates virtual filter galleries, a shared `_images/` folder,
EXIF metadata, statistics and the available photo viewer modes.

## Features

1. **Shared images** in `source/_images/` provide one pool for filtered galleries.
2. **Filter galleries** use TOML front matter in `_index.revela`:
   - `01 Galleries/01 Canon Only/` selects Canon EXIF data.
   - `01 Galleries/02 Sony Only/` selects Sony EXIF data.
   - `01 Galleries/03 Landscapes/` selects landscape orientation.
   - `01 Galleries/04 Portraits/` selects portrait orientation.
   - `01 Galleries/05 Night Photos/` selects ISO 3200 and above.
3. **Photo viewer modes** demonstrate `lightbox`, `none` and `page`.
4. **Statistics** uses the Statistics plugin template in `06 Statistics/`.

Fourteen JPEG fixtures are already checked in below `source/_images/`, so no
image-generation setup is required.

## Generate the Site

From the repository:

```powershell
Push-Location samples/showcase
dotnet run --project ../../src/Cli.Embedded -- generate all
Pop-Location
```

`generate all` runs scan, plugin steps, page rendering and image processing. With
an installed Standalone build, the equivalent command is:

```bash
revela generate all
```

Preview the result with `revela serve`.

## Optional: Recreate a Fixture

`scripts/generate-test-image.ps1` requires Windows, System.Drawing and ExifTool.
For example, from the repository root:

```powershell
$outDir = "samples/showcase/source/_images"

pwsh scripts/generate-test-image.ps1 `
    -OutPath "$outDir/canon-landscape-001.jpg" `
    -Width 1920 `
    -Height 1280 `
    -CameraMake Canon `
    -CameraModel "EOS R5" `
    -ISO 100
```

You can also replace the sample cards with any JPEG files containing EXIF data.
The checked-in cards include XMP title and description metadata. The generator
script does not write those fields, so newly generated cards have no title or
description until a photo editor adds them.

## Filter Examples

The expressions below match the current filter parser:

```text
# Comparisons
exif.make == 'Canon'
filename != 'test.jpg'
exif.iso >= 1600
exif.iso < 400

# Date functions
year(dateTaken) == 2024
month(dateTaken) == 12

# String functions
contains(filename, 'portrait')
starts_with(filename, 'IMG_')
ends_with(filename, '.jpg')
contains(lower(filename), 'portrait')

# Logical operators and precedence
exif.make == 'Canon' and year(dateTaken) == 2024
exif.make == 'Canon' or exif.make == 'Sony'
not contains(filename, 'draft')
(exif.make == 'Canon' or exif.make == 'Sony') and exif.iso >= 800
```

## Project Structure

```text
showcase/
├── project.json
├── site.json
├── source/
│   ├── _index.revela
│   ├── _images/
│   │   ├── canon-*.jpg
│   │   ├── sony-*.jpg
│   │   ├── nikon-*.jpg
│   │   ├── landscapes/
│   │   └── portraits/
│   ├── 01 Galleries/
│   │   ├── 01 Canon Only/_index.revela
│   │   ├── 02 Sony Only/_index.revela
│   │   ├── 03 Landscapes/_index.revela
│   │   ├── 04 Portraits/_index.revela
│   │   ├── 05 Night Photos/_index.revela
│   │   └── 06 Statistics/_index.revela
│   └── filter-reference/_index.revela
└── output/                         # generated and gitignored
```

The same sample is generated in PR CI and verified for pages, links, image
variants and theme assets with `scripts/verify-samples.ps1`.
