<#
.SYNOPSIS
  Liest die Version aus einem Tag (v0.2.0) oder einer Eingabe (0.2.0) und prüft sie.

.DESCRIPTION
  Wird vom Release-Workflow benutzt und läuft in der CI bei jedem Pull Request mit – so fällt ein Fehler
  in diesem Skript vor dem Release auf, nicht erst beim Taggen.

  Wichtig für alle PowerShell-Skripte hier: in doppelt angeführten Zeichenketten nur gerade
  Anführungszeichen verwenden. PowerShell liest auch die typografischen („ “ ”) als Zeichenketten-Ende.

.EXAMPLE
  ./build/release-version.ps1 -Ref v0.2.0          # gibt 0.2.0 aus
  ./build/release-version.ps1 -Ref 0.3.0-beta.1    # Vorabversion
#>
param(
    [Parameter(Mandatory)][string]$Ref
)
$ErrorActionPreference = 'Stop'

$v = $Ref.Trim()
if ($v.StartsWith('v')) { $v = $v.Substring(1) }
if ($v -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.]*)?$') {
    throw ('"' + $v + '" ist keine gültige Version. Erwartet wird z. B. 0.2.0 oder 0.3.0-beta.1 (Tag: v0.2.0).')
}
$pre = if ($v.Contains('-')) { 'true' } else { 'false' }

# In GitHub Actions für die folgenden Schritte merken.
if ($env:GITHUB_ENV) {
    "VERSION=$v" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
    "PRERELEASE=$pre" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
}
Write-Host "Version $v (Vorabversion: $pre)"
$v
