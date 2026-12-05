<#
.SYNOPSIS
  Prüft, ob sich alle PowerShell-Teile der Workflows und die Skripte in build/ fehlerfrei einlesen lassen.

.DESCRIPTION
  Der Release-Workflow läuft nur beim Taggen. Ein Tippfehler darin fiele sonst erst auf, wenn ein Release
  schon unterwegs ist (so geschehen bei v0.1.0: typografische Anführungszeichen in einer Fehlermeldung).
  Die CI ruft dieses Skript bei jedem Pull Request auf. Es führt nichts aus, es liest nur.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$failed = 0

function Test-Source([string]$name, [string]$code) {
    $tokens = $null; $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseInput($code, [ref]$tokens, [ref]$errors)
    foreach ($e in $errors) {
        Write-Host ("FEHLER {0}, Zeile {1}: {2}" -f $name, $e.Extent.StartLineNumber, $e.Message) -ForegroundColor Red
        $script:failed++
    }
}

# 1. Skripte
foreach ($file in Get-ChildItem (Join-Path $root 'build') -Filter *.ps1) {
    Test-Source $file.Name (Get-Content $file.FullName -Raw -Encoding UTF8)
}

# 2. Mehrzeilige run-Blöcke der Workflows (auf den Windows-Runnern ist das PowerShell)
$blocks = 0
foreach ($file in Get-ChildItem (Join-Path $root '.github/workflows') -Filter *.yml) {
    $lines = Get-Content $file.FullName -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -notmatch '^(\s*)run:\s*\|\s*$') { continue }
        $indent = $Matches[1].Length
        $start = $i + 2
        $body = @()
        while ($i + 1 -lt $lines.Count -and ($lines[$i + 1].Trim() -eq '' -or ($lines[$i + 1] -match '^(\s*)' -and $Matches[1].Length -gt $indent))) {
            $i++
            $body += $lines[$i]
        }
        # Platzhalter von GitHub Actions sind kein PowerShell – für die Prüfung durch ein Wort ersetzen.
        $code = ($body -join "`n") -replace '\$\{\{.*?\}\}', 'x'
        Test-Source ("{0} (Block ab Zeile {1})" -f $file.Name, $start) $code
        $blocks++
    }
}

if ($failed) { throw "$failed Fehler in Skripten oder Workflows." }
Write-Host "Skripte und $blocks Workflow-Blöcke lassen sich fehlerfrei einlesen." -ForegroundColor Green
