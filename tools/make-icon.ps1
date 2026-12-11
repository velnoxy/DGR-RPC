# Generates PukeyRpcSettings\app.ico (original artwork: purple rounded tile with a cocktail glass).
param([string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'PukeyRpcSettings\app.ico'))
Add-Type -AssemblyName System.Drawing
function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
    $r = [int]($s * 0.22)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($s - $d - 1, 0, $d, $d, 270, 90)
    $path.AddArc($s - $d - 1, $s - $d - 1, $d, $d, 0, 90); $path.AddArc(0, $s - $d - 1, $d, $d, 90, 90); $path.CloseFigure()
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush ((New-Object System.Drawing.Rectangle 0, 0, $s, $s), [System.Drawing.Color]::FromArgb(255, 139, 108, 255), [System.Drawing.Color]::FromArgb(255, 84, 52, 214), 60)
    $g.FillPath($br, $path)
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single]([Math]::Max(1, $s * 0.06)))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    # glass bowl (triangle), stem, base
    $pts = @(
        (New-Object System.Drawing.PointF ($s * 0.24), ($s * 0.26)),
        (New-Object System.Drawing.PointF ($s * 0.76), ($s * 0.26)),
        (New-Object System.Drawing.PointF ($s * 0.50), ($s * 0.58)))
    $g.FillPolygon($white, $pts)
    $g.DrawLine($pen, [single]($s * 0.50), [single]($s * 0.56), [single]($s * 0.50), [single]($s * 0.76))
    $g.DrawLine($pen, [single]($s * 0.35), [single]($s * 0.77), [single]($s * 0.65), [single]($s * 0.77))
    # olive accent
    $acc = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 61, 214, 140))
    $g.FillEllipse($acc, [single]($s * 0.60), [single]($s * 0.14), [single]($s * 0.16), [single]($s * 0.16))
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    return , $ms.ToArray()
}
$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = foreach ($s in $sizes) { , (New-Frame $s) }
$fs = [System.IO.File]::Create($Out); $bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $frames[$i].Length
    $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s })); $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s }))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset); $offset += $len
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Flush(); $fs.Dispose()
"icon written: $Out ($((Get-Item $Out).Length) bytes)"
# 512 px PNG to upload as the small Rich Presence asset (key: small_icon)
$png = New-Frame 512
$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'assets'
New-Item $assets -ItemType Directory -Force | Out-Null
[System.IO.File]::WriteAllBytes((Join-Path $assets 'small_icon.png'), $png)
"png written: $assets\small_icon.png"
