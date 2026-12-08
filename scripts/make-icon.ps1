# Generates installer\assets\fort-tunnel.ico from simple vector-like shapes.
param(
    [string]$OutputPath,
    [string]$PreviewPath
)

if (-not $OutputPath) {
    $OutputPath = Join-Path $PSScriptRoot '..\installer\assets\fort-tunnel.ico'
}

Add-Type -AssemblyName System.Drawing

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$master = New-Object System.Drawing.Bitmap 256, 256
$g = [System.Drawing.Graphics]::FromImage($master)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$g.Clear([System.Drawing.Color]::Transparent)

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-TrainBodyPath([float]$x, [float]$y, [float]$w, [float]$h) {
    $top = 34.0
    $bottom = 12.0
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $top * 2, $top * 2, 180, 90)
    $path.AddArc($x + $w - $top * 2, $y, $top * 2, $top * 2, 270, 90)
    $path.AddArc($x + $w - $bottom * 2, $y + $h - $bottom * 2, $bottom * 2, $bottom * 2, 0, 90)
    $path.AddArc($x, $y + $h - $bottom * 2, $bottom * 2, $bottom * 2, 90, 90)
    $path.CloseFigure()
    return $path
}

$rect = New-Object System.Drawing.RectangleF 8, 8, 240, 240
$path = New-RoundedPath 8 8 240 240 48
$brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    $rect,
    [System.Drawing.Color]::FromArgb(255, 10, 78, 148),
    [System.Drawing.Color]::FromArgb(255, 18, 142, 190),
    45.0
)
$g.FillPath($brush, $path)
$brush.Dispose()
$path.Dispose()

# Tunnel arch.
$pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(230, 255, 255, 255)), 18
$pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawArc($pen, 58, 52, 140, 148, 180, 180)
$g.DrawLine($pen, 58, 126, 58, 196)
$g.DrawLine($pen, 198, 126, 198, 196)
$pen.Dispose()

# Train front leaving the tunnel.
$bodyBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
$body = New-TrainBodyPath 78 108 100 88
$g.FillPath($bodyBrush, $body)
$body.Dispose()

# Pantograph.
$pantograph = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 7
$pantograph.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$pantograph.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$g.DrawLine($pantograph, 102, 83, 154, 83)
$g.DrawLine($pantograph, 116, 108, 102, 84)
$g.DrawLine($pantograph, 140, 108, 154, 84)
$pantograph.Dispose()

# Windshield.
$windowBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 11, 82, 148))
$window = New-RoundedPath 94 122 68 34 13
$g.FillPath($windowBrush, $window)
$window.Dispose()

# Headlights.
$lightBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 201, 71))
$g.FillEllipse($lightBrush, 89, 165, 18, 18)
$g.FillEllipse($lightBrush, 149, 165, 18, 18)
$lightBrush.Dispose()

# Bumper.
$bumper = New-RoundedPath 88 186 80 10 5
$g.FillPath($windowBrush, $bumper)
$bumper.Dispose()

$windowBrush.Dispose()
$bodyBrush.Dispose()
$g.Dispose()

$images = @()
foreach ($size in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $ig = [System.Drawing.Graphics]::FromImage($bmp)
    $ig.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $ig.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $ig.DrawImage($master, 0, 0, $size, $size)
    $ig.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += ,$ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()
}

if ($PreviewPath) {
    $previewDir = Split-Path -Parent $PreviewPath
    if ($previewDir) { New-Item -ItemType Directory -Force $previewDir | Out-Null }
    $master.Save($PreviewPath, [System.Drawing.Imaging.ImageFormat]::Png)
}

$master.Dispose()

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $out
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $data = $images[$i]
    $writer.Write([Byte]$(if ($size -ge 256) { 0 } else { $size }))
    $writer.Write([Byte]$(if ($size -ge 256) { 0 } else { $size }))
    $writer.Write([Byte]0)
    $writer.Write([Byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$data.Length)
    $writer.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $images) {
    $writer.Write($data)
}
$writer.Flush()

$dir = Split-Path -Parent $OutputPath
New-Item -ItemType Directory -Force $dir | Out-Null
[System.IO.File]::WriteAllBytes($OutputPath, $out.ToArray())
$writer.Dispose()
$out.Dispose()
Write-Host "Wrote $OutputPath"
