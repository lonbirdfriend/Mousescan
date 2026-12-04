<#
.SYNOPSIS
  Baut Mouse Scan und erzeugt den Installer (Setup.exe) + Update-Pakete mit Velopack.

.EXAMPLE
  ./build/pack.ps1                       # Version aus Directory.Build.props
  ./build/pack.ps1 -Version 0.2.0 -RepoUrl https://github.com/<owner>/mouse-scan

  Ergebnis in artifacts/releases:
    MouseScan-win-Setup.exe     → für Endnutzer: Doppelklick, fertig (keine Adminrechte)
    MouseScan-win-Portable.zip  → ohne Installation (z. B. USB-Stick)
    *.nupkg, releases.win.json  → Update-Feed (wird in CI an das GitHub Release gehängt)
#>
param(
    [string]$Version = "",
    [string]$RepoUrl = "",
    # Zielordner für Installer und Update-Feed (Standard: artifacts/releases)
    [string]$OutputDir = ""
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
Write-Host "Mouse Scan $Version" -ForegroundColor Cyan

$publish = Join-Path $root 'artifacts/publish'
$releases = if ($OutputDir) { $OutputDir } else { Join-Path $root 'artifacts/releases' }
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

dotnet tool restore
if ($LASTEXITCODE) { throw "dotnet tool restore fehlgeschlagen" }

dotnet publish src/MouseScan.App -c Release -r win-x64 --self-contained `
    -o $publish -p:Version=$Version -p:UpdateRepoUrl=$RepoUrl
if ($LASTEXITCODE) { throw "dotnet publish fehlgeschlagen" }

dotnet vpk pack `
    --packId MouseScan `
    --packVersion $Version `
    --packDir $publish `
    --runtime win-x64 `
    --mainExe MouseScan.exe `
    --packTitle "Mouse Scan" `
    --packAuthors "Mouse Scan Contributors" `
    --icon assets/mousescan.ico `
    --outputDir $releases
if ($LASTEXITCODE) { throw "vpk pack fehlgeschlagen" }

Write-Host "Fertig: $releases" -ForegroundColor Green
