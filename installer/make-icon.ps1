# Generates src/VComDriver.App/Assets/app.ico (blue tile with a DB-9 connector), sizes 16-256, PNG-encoded entries.
param([string]$Out = (Join-Path $PSScriptRoot '..\src\VComDriver.App\Assets\app.ico'))

Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [single]$size
    $r = $s * 0.22; $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0.5, 0.5, $d, $d, 180, 90)
    $path.AddArc($s - 0.5 - $d, 0.5, $d, $d, 270, 90)
    $path.AddArc($s - 0.5 - $d, $s - 0.5 - $d, $d, $d, 0, 90)
    $path.AddArc(0.5, $s - 0.5 - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x25, 0x63, 0xEB))
    $g.FillPath($blue, $path)
    $pts = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new($s * 0.16, $s * 0.32), [System.Drawing.PointF]::new($s * 0.84, $s * 0.32),
        [System.Drawing.PointF]::new($s * 0.74, $s * 0.70), [System.Drawing.PointF]::new($s * 0.26, $s * 0.70))
    $g.FillPolygon([System.Drawing.Brushes]::White, $pts)
    $pin = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x1E, 0x3A, 0x8A))
    $dot = [Math]::Max(1.5, $s * 0.075)
    for ($i = 0; $i -lt 5; $i++) { $g.FillEllipse($pin, $s * (0.27 + $i * 0.115) - $dot / 2, $s * 0.43 - $dot / 2, $dot, $dot) }
    for ($i = 0; $i -lt 4; $i++) { $g.FillEllipse($pin, $s * (0.325 + $i * 0.115) - $dot / 2, $s * 0.58 - $dot / 2, $dot, $dot) }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) { ,(New-IconPng $sz) }

$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $images[$i].Length
    $w.Write([byte]($sz % 256)); $w.Write([byte]($sz % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
Write-Host "Wrote $Out"
