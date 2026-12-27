# Draws src\HostsPal\Assets\hostspal.ico (16–256 px) from the logo geometry.
# Usage (Windows PowerShell 5.1):  powershell -File tools\make-icon.ps1
param([string]$Out = "$PSScriptRoot\..\src\HostsPal\Assets\hostspal.ico")

Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Coordinates as in the SVG (64 px grid)
    $k = $s / 64.0
    $g.ScaleTransform($k, $k)

    $bg = New-RoundedRect 0 0 64 64 14
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 64, 64), ([System.Drawing.Color]::FromArgb(255, 0x14, 0xB8, 0xA6)), ([System.Drawing.Color]::FromArgb(255, 0x25, 0x63, 0xEB))
    $g.FillPath($grad, $bg)

    # Schild
    $shield = New-Object System.Drawing.Drawing2D.GraphicsPath
    $shield.AddLine(32, 10, 49, 16.5)
    $shield.AddLine(49, 16.5, 49, 30.5)
    $shield.AddBezier(49, 30.5, 49, 41.5, 41.5, 49.5, 32, 53.5)
    $shield.AddBezier(32, 53.5, 22.5, 49.5, 15, 41.5, 15, 30.5)
    $shield.AddLine(15, 30.5, 15, 16.5)
    $shield.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $shield)

    # Check mark, bolder at small sizes
    $width = if ($s -le 20) { 7 } elseif ($s -le 32) { 6 } else { 5 }
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 0x1D, 0x4E, 0xD8)), $width
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF 24, 31.5),
        (New-Object System.Drawing.PointF 29.5, 37),
        (New-Object System.Drawing.PointF 40.5, 26)))

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}

$Out = [System.IO.Path]::GetFullPath($Out)
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close()

# Preview PNG (256 px)
[System.IO.File]::WriteAllBytes([System.IO.Path]::ChangeExtension($Out, '.png'), $pngs[-1])
"OK: $Out"
