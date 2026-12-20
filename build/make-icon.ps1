# Erzeugt assets/mousescan.ico (Ampel + Scanlinien) in mehreren Größen.
# Aufruf: powershell -ExecutionPolicy Bypass -File build/make-icon.ps1
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'assets\mousescan.ico'
$sizes = 16, 24, 32, 48, 64, 128, 256

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $r = [single]($s * 0.22)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $w = [single]($s - 1)
    $path.AddArc(0, 0, $r, $r, 180, 90); $path.AddArc($w - $r, 0, $r, $r, 270, 90)
    $path.AddArc($w - $r, $w - $r, $r, $r, 0, 90); $path.AddArc(0, $w - $r, $r, $r, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 22, 24, 28))), $path)

    # Ampel: Grün, Gelb, Rot von oben nach unten
    $d = [single]($s * 0.22); $x = [single]($s * 0.12)
    $cols = @([System.Drawing.Color]::FromArgb(255, 46, 158, 68), [System.Drawing.Color]::FromArgb(255, 242, 194, 0), [System.Drawing.Color]::FromArgb(255, 214, 58, 47))
    for ($i = 0; $i -lt 3; $i++) {
        $y = [single]($s * 0.12 + $i * $s * 0.27)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $cols[$i]), $x, $y, $d, $d)
    }

    # Scanlinien (Fadenkreuz)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 212, 0)), ([single][Math]::Max(1.5, $s * 0.06))
    $lx = [single]($s * 0.68); $ly = [single]($s * 0.58)
    $g.DrawLine($pen, $lx, [single]($s * 0.1), $lx, [single]($s * 0.9))
    $g.DrawLine($pen, [single]($s * 0.42), $ly, [single]($s * 0.92), $ly)
    $rc = [single]($s * 0.13)
    $g.DrawEllipse((New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single][Math]::Max(1, $s * 0.035))), $lx - $rc, $ly - $rc, 2 * $rc, 2 * $rc)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$pngs = @(); foreach ($s in $sizes) { $pngs += , (New-IconPng $s) }
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
Write-Host "Icon geschrieben: $out"

# Große PNG-Fassung: daraus baut build/pack-mac.sh das Mac-Symbol (.icns).
$png = Join-Path $root 'assets\mousescan-1024.png'
[System.IO.File]::WriteAllBytes($png, (New-IconPng 1024))
Write-Host "PNG geschrieben: $png"
