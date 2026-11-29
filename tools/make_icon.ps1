# Generates Autocopy.ico (multi-size, PNG-compressed entries) with System.Drawing only.
param(
    [string]$Out = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Autocopy.ico')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([System.Drawing.RectangleF]$r, [single]$d) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($r.X, $r.Y, $d, $d, 180, 90)
    $path.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
    $path.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconBitmap([int]$s) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $u = [single]($s / 16.0)

    # rounded background with a blue-teal gradient
    $bg = [System.Drawing.RectangleF]::new([single](0.5 * $u), [single](0.5 * $u), [single](15 * $u), [single](15 * $u))
    $path = New-RoundedPath $bg ([single](3.5 * $u))
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        $bg,
        [System.Drawing.Color]::FromArgb(255, 37, 99, 235),
        [System.Drawing.Color]::FromArgb(255, 13, 148, 136),
        [single]45.0)
    $g.FillPath($brush, $path)
    $brush.Dispose(); $path.Dispose()

    # white page
    $page = [System.Drawing.RectangleF]::new([single](4.5 * $u), [single](4.5 * $u), [single](7 * $u), [single](9 * $u))
    $path = New-RoundedPath $page ([single](1.2 * $u))
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillPath($white, $path)
    $white.Dispose(); $path.Dispose()

    # clip
    $clip = [System.Drawing.RectangleF]::new([single](6 * $u), [single](2.5 * $u), [single](4 * $u), [single](3 * $u))
    $path = New-RoundedPath $clip ([single](1.2 * $u))
    $cb = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 64, 175))
    $g.FillPath($cb, $path)
    $cb.Dispose(); $path.Dispose()

    # text lines on the page (too small below 24 px)
    if ($s -ge 24) {
        $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(255, 148, 163, 184), [single]([Math]::Max(1.0, 0.9 * $u)))
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawLine($pen, [single](6 * $u), [single](7.8 * $u), [single](10 * $u), [single](7.8 * $u))
        $g.DrawLine($pen, [single](6 * $u), [single](9.8 * $u), [single](9 * $u), [single](9.8 * $u))
        $pen.Dispose()
    }

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 256)
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $ms.Dispose(); $bmp.Dispose()
}

$outDir = Split-Path $Out -Parent
if ($outDir -and -not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]; $d = $pngs[$i]
        $w = if ($s -ge 256) { 0 } else { $s }
        $bw.Write([byte]$w); $bw.Write([byte]$w); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset)
        $offset += $d.Length
    }
    foreach ($d in $pngs) { $bw.Write($d) }
} finally {
    $bw.Close(); $fs.Close()
}
Write-Host "OK: $Out"
