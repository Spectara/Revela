Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$cliProject = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/Cli.Embedded/Cli.Embedded.csproj'
$fixtureRoot = [IO.Directory]::CreateTempSubdirectory('revela-verify-samples-test-').FullName

function Assert-Rejected {
    param(
        [string]$Markup,
        [string]$ExpectedDiagnostic
    )

    Set-Content -LiteralPath $indexPath -Value "<html><body>$Markup</body></html>"
    try {
        & $verifier -Samples revela-website -CliProject $cliProject -UseExistingOutput
    } catch {
        if ($_.Exception.Message.Contains($ExpectedDiagnostic, [StringComparison]::Ordinal)) {
            return
        }
        throw
    }
    throw "Verifier did not reject: $ExpectedDiagnostic"
}

try {
    $scripts = New-Item -ItemType Directory -Path (Join-Path $fixtureRoot 'scripts')
    $verifier = Join-Path $scripts.FullName 'verify-samples.ps1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify-samples.ps1') -Destination $verifier

    $samplePath = Join-Path $fixtureRoot 'samples/revela-website'
    $outputPath = Join-Path $samplePath 'output'
    $indexPath = Join-Path $outputPath 'index.html'
    New-Item -ItemType Directory -Path (Join-Path $samplePath 'source'),
        (Join-Path $outputPath '_assets'), (Join-Path $outputPath 'images') -Force | Out-Null

    Set-Content -LiteralPath (Join-Path $samplePath 'project.json'), (Join-Path $samplePath 'site.json') -Value '{}'
    Set-Content -LiteralPath (Join-Path $samplePath 'source/_index.revela') -Value @('+++', 'title = "Sample"', '+++')
    Set-Content -LiteralPath (Join-Path $outputPath '404.html') -Value '<html><body>Not found</body></html>'
    Set-Content -LiteralPath (Join-Path $outputPath '_assets/main.css') -Value 'html {}'
    Set-Content -LiteralPath (Join-Path $outputPath 'images/100.webp'), (Join-Path $outputPath 'images/200.webp') -Value 'fixture'
    Set-Content -LiteralPath (Join-Path $outputPath 'CNAME') -Value 'revela.website'
    Set-Content -LiteralPath (Join-Path $outputPath 'sitemap.xml') -Value '<urlset/>'
    New-Item -ItemType File -Path (Join-Path $outputPath '.nojekyll') | Out-Null

    Assert-Rejected `
        -Markup '<a href="__DOWNLOAD_URL_WIN_X64_STANDALONE__">Download</a>' `
        -ExpectedDiagnostic "unresolved placeholder '__DOWNLOAD_URL_WIN_X64_STANDALONE__'"
    Assert-Rejected `
        -Markup '<img srcset="images/100.webp 100w, images/missing.webp 200w">' `
        -ExpectedDiagnostic 'images/missing.webp'

    Set-Content -LiteralPath $indexPath -Value @'
<html><body>
<a href="https://example.invalid/revela.zip">Download</a>
<img srcset="images/100.webp 100w, images/200.webp 200w">
</body></html>
'@
    & $verifier -Samples revela-website -CliProject $cliProject -UseExistingOutput
    Write-Host 'Sample verifier regression checks passed.'
} finally {
    Remove-Item -LiteralPath $fixtureRoot -Recurse -Force
}
