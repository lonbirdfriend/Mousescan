<#
.SYNOPSIS
  Setzt den Text des GitHub Release: Installationshinweise (Windows und Mac) und die Änderungen.

.DESCRIPTION
  Läuft im Release-Workflow nach dem Hochladen der Windows- und noch einmal nach dem der Mac-Dateien.
  Erwartet VERSION, REPO_URL, GITHUB_REPOSITORY und GH_TOKEN als Umgebungsvariablen.
  In doppelt angeführten Zeichenketten nur gerade Anführungszeichen verwenden (siehe release-version.ps1).
#>
$ErrorActionPreference = 'Stop'
$tag = "v$env:VERSION"
$changes = gh api "repos/$env:GITHUB_REPOSITORY/releases/generate-notes" -f tag_name=$tag --jq .body
$intro = @(
  '## Installation',
  '',
  "**[⬇ MouseScan-win-Setup.exe herunterladen]($env:REPO_URL/releases/download/$tag/MouseScan-win-Setup.exe)** und doppelklicken – fertig.",
  'Adminrechte und .NET sind nicht nötig. Mouse Scan startet danach von selbst und führt durch die Einrichtung.',
  'Wer Mouse Scan schon installiert hat, bekommt diese Version automatisch.',
  '',
  'Der Installer ist noch nicht signiert. Zeigt Windows „Der Computer wurde durch Windows geschützt“:',
  '*Weitere Informationen* → *Trotzdem ausführen*.',
  '',
  '`MouseScan-win-Portable.zip` läuft ohne Installation (z. B. vom USB-Stick). Die übrigen Dateien braucht nur das automatische Update.',
  '',
  '### Mac',
  '',
  "**[⬇ Apple Silicon (M1 und neuer)]($env:REPO_URL/releases/download/$tag/MouseScan-osx-arm64-Setup.pkg)** · [Intel-Mac]($env:REPO_URL/releases/download/$tag/MouseScan-osx-x64-Setup.pkg) – Installer öffnen und durchklicken.",
  'Der Mac-Installer ist noch nicht von Apple beglaubigt. Meldet macOS, die Datei könne nicht überprüft werden:',
  '*Systemeinstellungen → Datenschutz & Sicherheit → Dennoch öffnen*.',
  'Beim ersten Start fragt Mouse Scan nach *Bedienungshilfen* und *Eingabeüberwachung* – beides einmal erlauben.',
  '(Die Mac-Dateien erscheinen ein paar Minuten nach den Windows-Dateien.)',
  ''
)
($intro + $changes) -join "`n" | Out-File notes.md -Encoding utf8
gh release edit $tag --repo $env:GITHUB_REPOSITORY --notes-file notes.md
