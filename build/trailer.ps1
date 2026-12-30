# Erzeugt den Trailer (knapp 1 Minute, 1080p60, mit Ton).
# Die Bilder rechnet die App selbst (echte Leiste, echte Steuerung), den Ton baut trailer-musik.py aus der
# Ereignisliste, die dabei entsteht (jeder Druck, jeder Schritt der Markierung) – Bild und Ton passen so von selbst.
# Aufruf: ./build/trailer.ps1 [-Out docs/media/mousescan-trailer.mp4] [-NurTon]
#   -NurTon: die Bilder nicht neu rechnen (dauert rund 10 Minuten), nur den Ton neu erzeugen und zusammenfügen.
# Braucht: gebaute Windows-App (dotnet build), ffmpeg im PATH, Python mit numpy.
param(
    [string]$Out = "docs/media/mousescan-trailer.mp4",
    [string]$Exe = "src/MouseScan.App/bin/Debug/net10.0-windows/MouseScan.exe",
    [switch]$NurTon
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $work = Join-Path $root "artifacts/trailer"
    New-Item -ItemType Directory -Force $work | Out-Null
    $video = Join-Path $work "trailer-video.mp4"
    $music = Join-Path $work "trailer-musik.wav"

    if (-not $NurTon) {
        Write-Host "Bilder rechnen …"
        Remove-Item $video, "$video.taps.txt" -ErrorAction SilentlyContinue   # nichts Altes weiterverwenden, falls das Rechnen scheitert
        & $Exe --trailer $video | Out-Null
    }
    if (-not (Test-Path $video) -or -not (Test-Path "$video.taps.txt")) { throw "Kein Video entstanden – siehe Protokoll in %APPDATA%\MouseScan\logs" }

    Write-Host "Ton erzeugen …"
    python (Join-Path $PSScriptRoot "trailer-musik.py") "$video.taps.txt" $music
    if ($LASTEXITCODE -ne 0) { throw "Ton fehlgeschlagen" }

    Write-Host "Zusammenfügen …"
    $outFull = Join-Path $root $Out
    New-Item -ItemType Directory -Force (Split-Path $outFull -Parent) | Out-Null
    # Die Lautheit (-16 LUFS) stellt schon trailer-musik.py ein – hier wird nur noch zusammengefügt.
    ffmpeg -y -loglevel error -i $video -i $music -map 0:v -map 1:a -c:v copy `
        -c:a aac -b:a 192k -ar 48000 -shortest -movflags +faststart $outFull
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg fehlgeschlagen" }
    Write-Host "Fertig: $Out"
}
finally { Pop-Location }
