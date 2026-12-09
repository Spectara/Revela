<#
.SYNOPSIS
    Generates and verifies the checked-in sample projects.

.DESCRIPTION
    Validates the sample source conventions, generates local-only samples with
    Cli.Embedded, and checks the resulting pages, local links, assets, images,
    CNAME and .nojekyll files. The OneDrive project is generated from its
    checked-in offline source, not from the local sync directory.

.PARAMETER Samples
    Samples to generate. Supported values are showcase, calendar, onedrive and
    revela-website.

.PARAMETER Configuration
    MSBuild configuration whose Cli.Embedded build should be reused.

.PARAMETER CliProject
    Path to Cli.Embedded, relative to the repository root unless absolute.

.PARAMETER UseExistingOutput
    Verify the checked-out sample output instead of generating into a temporary
    copy. Intended for workflows that already generated the sample.
#>
[CmdletBinding()]
param(
    [ValidateSet('showcase', 'calendar', 'onedrive', 'revela-website')]
    [string[]]$Samples = @('showcase', 'calendar', 'onedrive', 'revela-website'),

    [string]$Configuration = 'Release',

    [string]$CliProject = 'src/Cli.Embedded/Cli.Embedded.csproj',

    [switch]$UseExistingOutput
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$samplesRoot = Join-Path $repoRoot 'samples'
$cliProjectPath = if ([IO.Path]::IsPathRooted($CliProject)) {
    $CliProject
} else {
    Join-Path $repoRoot $CliProject
}
$stagingRoot = Join-Path ([IO.Path]::GetTempPath()) "revela-sample-check-$([Guid]::NewGuid().ToString('N'))"

function Get-FrontMatter {
    param(
        [Parameter(Mandatory)]
        [string]$Path
    )

    $content = Get-Content -LiteralPath $Path -Raw
    $match = [regex]::Match(
        $content,
        '\A\ufeff?\+\+\+\r?\n(?<frontmatter>.*?)\r?\n\+\+\+(?:\r?\n|\z)',
        [Text.RegularExpressions.RegexOptions]::Singleline)

    if (-not $match.Success) {
        throw "Expected TOML +++ front matter in '$Path'."
    }

    return $match.Groups['frontmatter'].Value
}

function Test-SampleSource {
    param(
        [Parameter(Mandatory)]
        [string]$SamplePath
    )

    foreach ($required in @('project.json', 'site.json', 'source')) {
        $path = Join-Path $SamplePath $required
        if (-not (Test-Path -LiteralPath $path)) {
            throw "Sample '$SamplePath' is missing '$required'."
        }
    }

    $indexes = @(Get-ChildItem -LiteralPath (Join-Path $SamplePath 'source') `
            -Filter '_index.revela' -File -Recurse)
    if ($indexes.Count -eq 0) {
        throw "Sample '$SamplePath' has no _index.revela files."
    }

    foreach ($index in $indexes) {
        Get-FrontMatter -Path $index.FullName | Out-Null
    }

    $legacyIndexes = @(Get-ChildItem -LiteralPath (Join-Path $SamplePath 'source') `
            -Filter '_index.md' -File -Recurse)
    if ($legacyIndexes.Count -gt 0) {
        throw "Sample '$SamplePath' still contains legacy _index.md files: $(
            $legacyIndexes.FullName -join ', ')"
    }
}

function Copy-Sample {
    param(
        [Parameter(Mandatory)]
        [string]$Source,

        [Parameter(Mandatory)]
        [string]$Target,

        [switch]$UseOfflineSource
    )

    New-Item -ItemType Directory -Path $Target -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        if ($item.Name -in @('output', '.revela', '.cache', 'images')) {
            continue
        }

        if ($UseOfflineSource -and $item.Name -eq 'source') {
            continue
        }

        $targetName = if ($UseOfflineSource -and $item.Name -eq 'offline-source') {
            'source'
        } else {
            $item.Name
        }
        Copy-Item -LiteralPath $item.FullName `
            -Destination (Join-Path $Target $targetName) `
            -Recurse -Force
    }
}

function Set-VerificationDownloadUrls {
    param(
        [Parameter(Mandatory)]
        [string]$SamplePath
    )

    $tokenPattern = [regex]'__DOWNLOAD_URL_[A-Z0-9_]+__'
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $SamplePath 'source') `
            -Filter '*.revela' -File -Recurse) {
        $content = Get-Content -LiteralPath $file.FullName -Raw
        $updated = $tokenPattern.Replace($content, 'https://example.invalid/revela-download')
        if ($updated -cne $content) {
            Set-Content -LiteralPath $file.FullName -Value $updated -NoNewline
        }
    }
}

function Get-SampleSlug {
    param(
        [Parameter(Mandatory)]
        [string]$Segment
    )

    $slug = [regex]::Replace($Segment, '^\d+\s+', '')
    $slug = [regex]::Replace($slug, '\s+', '-')
    return $slug.Trim('-').ToLowerInvariant()
}

function Get-ExpectedPages {
    param(
        [Parameter(Mandatory)]
        [string]$SamplePath
    )

    $sourceRoot = Join-Path $SamplePath 'source'
    $pages = [Collections.Generic.List[string]]::new()
    foreach ($index in Get-ChildItem -LiteralPath $sourceRoot `
            -Filter '_index.revela' -File -Recurse) {
        $frontMatter = Get-FrontMatter -Path $index.FullName
        if ($frontMatter -match '(?m)^\s*container\s*=\s*true\s*$') {
            continue
        }

        $relativeDirectory = [IO.Path]::GetRelativePath($sourceRoot, $index.DirectoryName)
        if ($relativeDirectory -eq '.') {
            $pages.Add('index.html')
            continue
        }

        $segments = $relativeDirectory.Split(
            [IO.Path]::DirectorySeparatorChar,
            [IO.Path]::AltDirectorySeparatorChar
        ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        $slugs = @($segments | ForEach-Object { Get-SampleSlug -Segment $_ })

        $slugMatch = [regex]::Match(
            $frontMatter,
            '(?m)^\s*slug\s*=\s*"(?<slug>[^"]+)"\s*$')
        if ($slugMatch.Success -and $slugs.Count -gt 0) {
            $slugs[$slugs.Count - 1] = $slugMatch.Groups['slug'].Value
        }

        $pages.Add(($slugs -join '/') + '/index.html')
    }

    return @($pages | Sort-Object)
}

function Resolve-LocalTarget {
    param(
        [Parameter(Mandatory)]
        [string]$OutputRoot,

        [Parameter(Mandatory)]
        [string]$ContainingFile,

        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Reference
    )

    $reference = [Net.WebUtility]::HtmlDecode($Reference.Trim())
    if ([string]::IsNullOrWhiteSpace($reference) -or
        $reference.StartsWith('#', [StringComparison]::Ordinal) -or
        $reference.StartsWith('//', [StringComparison]::Ordinal) -or
        $reference -match '^__DOWNLOAD_URL_[A-Z0-9_]+__$' -or
        $reference -match '^(?:https?:|mailto:|tel:|data:|javascript:)' -or
        $reference.StartsWith('?', [StringComparison]::Ordinal)) {
        return $null
    }

    $reference = ($reference -split '[#?]', 2)[0]
    if ([string]::IsNullOrWhiteSpace($reference)) {
        return $null
    }

    $decoded = [Uri]::UnescapeDataString($reference).Replace('/', [IO.Path]::DirectorySeparatorChar)
    $candidate = if ($decoded.StartsWith([IO.Path]::DirectorySeparatorChar)) {
        Join-Path $OutputRoot $decoded.TrimStart([IO.Path]::DirectorySeparatorChar)
    } else {
        Join-Path (Split-Path -Parent $ContainingFile) $decoded
    }
    $candidate = [IO.Path]::GetFullPath($candidate)
    $rootPrefix = [IO.Path]::GetFullPath($OutputRoot).TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar
    ) + [IO.Path]::DirectorySeparatorChar
    if (-not $candidate.Equals(
            [IO.Path]::GetFullPath($OutputRoot),
            [StringComparison]::OrdinalIgnoreCase) -and
        -not $candidate.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        return "[outside output] $Reference"
    }

    $possibilities = @($candidate)
    if (Test-Path -LiteralPath $candidate -PathType Container) {
        $possibilities += Join-Path $candidate 'index.html'
    } elseif (-not [IO.Path]::HasExtension($candidate)) {
        $possibilities += Join-Path $candidate 'index.html'
        $possibilities += "$candidate.html"
    }

    foreach ($path in $possibilities) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            return $null
        }
    }

    return $Reference
}

function Test-GeneratedSite {
    param(
        [Parameter(Mandatory)]
        [string]$SampleName,

        [Parameter(Mandatory)]
        [string]$SamplePath
    )

    $outputRoot = Join-Path $SamplePath 'output'
    if (-not (Test-Path -LiteralPath $outputRoot -PathType Container)) {
        throw "Sample '$SampleName' did not create an output directory."
    }

    foreach ($expectedPage in Get-ExpectedPages -SamplePath $SamplePath) {
        $path = Join-Path $outputRoot $expectedPage
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Sample '$SampleName' is missing expected page '$expectedPage'."
        }
        if ((Get-Item -LiteralPath $path).Length -eq 0) {
            throw "Sample '$SampleName' generated an empty page '$expectedPage'."
        }
    }

    $notFoundPath = Join-Path $outputRoot '404.html'
    if (-not (Test-Path -LiteralPath $notFoundPath -PathType Leaf) -or
        (Get-Item -LiteralPath $notFoundPath).Length -eq 0) {
        throw "Sample '$SampleName' did not generate a non-empty 404.html."
    }

    $htmlFiles = @(Get-ChildItem -LiteralPath $outputRoot -Filter '*.html' -File -Recurse)
    if ($htmlFiles.Count -eq 0) {
        throw "Sample '$SampleName' generated no HTML pages."
    }

    $missing = [Collections.Generic.List[string]]::new()
    foreach ($html in $htmlFiles) {
        $content = Get-Content -LiteralPath $html.FullName -Raw
        if ($content -notmatch '<html(?:\s|>)') {
            $missing.Add("$($html.FullName): no <html> element")
        }
        if ($content -match '(?<![A-Z0-9_])__(?!DOWNLOAD_URL_)[A-Z0-9_]+__(?![A-Z0-9_])') {
            $missing.Add("$($html.FullName): unresolved placeholder '$($Matches[0])'")
        }

        foreach ($match in [regex]::Matches(
                $content,
                '\b(?:href|src|poster)="(?<value>[^"]+)"',
                [Text.RegularExpressions.RegexOptions]::IgnoreCase)) {
            $problem = Resolve-LocalTarget `
                -OutputRoot $outputRoot `
                -ContainingFile $html.FullName `
                -Reference $match.Groups['value'].Value
            if ($problem) {
                $missing.Add("$($html.FullName): $problem")
            }
        }

        foreach ($srcset in [regex]::Matches(
                $content,
                '\bsrcset="(?<value>[^"]+)"',
                [Text.RegularExpressions.RegexOptions]::IgnoreCase)) {
            foreach ($candidate in ($srcset.Groups['value'].Value -split ',')) {
                $reference = ($candidate -split '\s+', 2)[0]
                $problem = Resolve-LocalTarget `
                    -OutputRoot $outputRoot `
                    -ContainingFile $html.FullName `
                    -Reference $reference
                if ($problem) {
                    $missing.Add("$($html.FullName): $problem")
                }
            }
        }
    }

    foreach ($css in Get-ChildItem -LiteralPath $outputRoot `
            -Filter '*.css' -File -Recurse) {
        $content = Get-Content -LiteralPath $css.FullName -Raw
        foreach ($match in [regex]::Matches(
                $content,
                'url\(\s*[''"]?(?<value>[^)''"]+)[''"]?\s*\)',
                [Text.RegularExpressions.RegexOptions]::IgnoreCase)) {
            $problem = Resolve-LocalTarget `
                -OutputRoot $outputRoot `
                -ContainingFile $css.FullName `
                -Reference $match.Groups['value'].Value
            if ($problem) {
                $missing.Add("$($css.FullName): $problem")
            }
        }
    }

    if ($missing.Count -gt 0) {
        throw "Generated site '$SampleName' has invalid references:$(
            [Environment]::NewLine)$($missing | Select-Object -First 20 | Join-String -Separator ([Environment]::NewLine))"
    }

    $assets = @(Get-ChildItem -LiteralPath (Join-Path $outputRoot '_assets') `
            -File -Recurse -ErrorAction SilentlyContinue)
    if ($assets.Count -eq 0) {
        throw "Sample '$SampleName' generated no theme assets."
    }

    if ($SampleName -in @('showcase', 'revela-website')) {
        $images = @(Get-ChildItem -LiteralPath (Join-Path $outputRoot 'images') `
                -File -Recurse -ErrorAction SilentlyContinue)
        if ($images.Count -eq 0) {
            throw "Sample '$SampleName' generated no image variants."
        }
    }

    if ($SampleName -eq 'revela-website') {
        $cnamePath = Join-Path $outputRoot 'CNAME'
        $noJekyllPath = Join-Path $outputRoot '.nojekyll'
        if (-not (Test-Path -LiteralPath $cnamePath -PathType Leaf) -or
            (Get-Content -LiteralPath $cnamePath -Raw).Trim() -cne 'revela.website') {
            throw "Website output must contain CNAME with 'revela.website'."
        }
        if (-not (Test-Path -LiteralPath $noJekyllPath -PathType Leaf)) {
            throw 'Website output is missing .nojekyll.'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $outputRoot 'sitemap.xml') -PathType Leaf)) {
            throw 'Website output is missing sitemap.xml.'
        }
    }

    Write-Host "${SampleName}: $($htmlFiles.Count) HTML files, $($assets.Count) assets verified."
}

try {
    if (-not (Test-Path -LiteralPath $cliProjectPath -PathType Leaf)) {
        throw "Cli.Embedded project not found at '$cliProjectPath'."
    }

    foreach ($sampleName in ($Samples | Sort-Object -Unique)) {
        $sourceSample = Join-Path $samplesRoot $sampleName
        if (-not (Test-Path -LiteralPath $sourceSample -PathType Container)) {
            throw "Unknown sample '$sampleName'."
        }

        if ($UseExistingOutput) {
            Test-SampleSource -SamplePath $sourceSample
            Test-GeneratedSite -SampleName $sampleName -SamplePath $sourceSample
            continue
        }

        $stagedSample = Join-Path $stagingRoot $sampleName
        Copy-Sample -Source $sourceSample -Target $stagedSample `
            -UseOfflineSource:($sampleName -eq 'onedrive')
        Test-SampleSource -SamplePath $stagedSample
        if ($sampleName -eq 'revela-website') {
            Set-VerificationDownloadUrls -SamplePath $stagedSample
        }

        Push-Location $stagedSample
        try {
            & dotnet run `
                --project $cliProjectPath `
                --configuration $Configuration `
                --no-build `
                --no-restore `
                -- generate all
            if ($LASTEXITCODE -ne 0) {
                throw "Generating sample '$sampleName' exited with code $LASTEXITCODE."
            }
        } finally {
            Pop-Location
        }

        Test-GeneratedSite -SampleName $sampleName -SamplePath $stagedSample
    }
} finally {
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }
}
