# Draws the Edaha icon and writes Assets\edaha.ico (+ edaha.png preview).
# Usage: powershell -ExecutionPolicy Bypass -File Assets\make_icon.ps1
# No extra installs needed (uses System.Drawing that ships with Windows).
#
# NOTE: keep this file ASCII-only. Windows PowerShell 5.1 reads a BOM-less
# script as the ANSI code page, and non-ASCII comments corrupt the parsing.
Add-Type -AssemblyName System.Drawing

$bg    = [System.Drawing.Color]::FromArgb(255, 30, 33, 39)
$blue  = [System.Drawing.Color]::FromArgb(255, 79, 193, 255)
$green = [System.Drawing.Color]::FromArgb(255, 126, 231, 135)

# All coordinates are on a 1024x1024 canvas and scaled per output size.
$trunkX = 370; $trunkTop = 250; $trunkBottom = 790
$forkY = 640                    # where the branch leaves the trunk
$tipX = 660; $tipY = 420        # branch end = base of the leaf
$lineW = 68

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 1024.0, $size / 1024.0)

    # Rounded-square background
    $r = 210; $m = 32; $e = 1024 - $m - 2 * $r
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($e, $m, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($e, $e, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($m, $e, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $bgBrush = New-Object System.Drawing.SolidBrush $bg
    $g.FillPath($bgBrush, $path)

    $greenBrush = New-Object System.Drawing.SolidBrush $green
    $blueBrush = New-Object System.Drawing.SolidBrush $blue
    $greenPen = New-Object System.Drawing.Pen $green, $lineW
    $bluePen = New-Object System.Drawing.Pen $blue, $lineW
    foreach ($p in $greenPen, $bluePen) {
        $p.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $p.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    }

    # Branch: leaves the trunk sideways, then bends upward (same curve as the app's graph)
    $k = 2.0 / 3.0
    $g.DrawBezier($greenPen,
        [float]$trunkX, [float]$forkY,
        [float]($trunkX + $k * ($tipX - $trunkX)), [float]$forkY,
        [float]$tipX, [float]($tipY + $k * ($forkY - $tipY)),
        [float]$tipX, [float]$tipY)

    # Leaf: drawn pointing up from the origin, then tilted to the right
    $len = 330; $wid = 150
    $leaf = New-Object System.Drawing.Drawing2D.GraphicsPath
    $leaf.AddBezier(0, 0, -$wid, -0.30 * $len, -0.75 * $wid, -0.80 * $len, 0, -$len)
    $leaf.AddBezier(0, -$len, 0.75 * $wid, -0.80 * $len, $wid, -0.30 * $len, 0, 0)
    $leaf.CloseFigure()
    $state = $g.Save()
    $g.TranslateTransform($tipX, $tipY + 20)
    $g.RotateTransform(24)
    $g.FillPath($greenBrush, $leaf)
    $g.Restore($state)

    # Trunk and commit dots
    $g.DrawLine($bluePen, $trunkX, $trunkTop, $trunkX, $trunkBottom)
    foreach ($y in $trunkTop, $forkY, $trunkBottom) {
        $g.FillEllipse($bgBrush, $trunkX - 92, $y - 92, 184, 184)
        $g.FillEllipse($blueBrush, $trunkX - 66, $y - 66, 132, 132)
    }

    $g.Dispose()
    return $bmp
}

# Icon frame bytes: PNG for 256px, classic 32-bit DIB (+ empty AND mask) for
# smaller sizes, which every icon reader understands.
function Get-FrameBytes([System.Drawing.Bitmap]$bmp) {
    $size = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    if ($size -ge 256) {
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return , $ms.ToArray()
    }

    $rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($size * $size * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskRow = [int]([math]::Floor(($size + 31) / 32)) * 4
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([uint32]40); $bw.Write([int32]$size); $bw.Write([int32]($size * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
    $bw.Write([uint32]($pixels.Length + $maskRow * $size))
    $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($row = $size - 1; $row -ge 0; $row--) { $bw.Write($pixels, $row * $size * 4, $size * 4) }
    $bw.Write((New-Object byte[] ($maskRow * $size)))
    $bw.Flush()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = @()
foreach ($s in $sizes) {
    $frameBmp = New-IconBitmap $s
    $frames += , (Get-FrameBytes $frameBmp)
    $frameBmp.Dispose()
}

# ICO file: header + directory + frame data
$out = Join-Path $PSScriptRoot 'edaha.ico'
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $w.Write([byte[]]$f) }
$w.Dispose()

# 256px PNG preview
$preview = New-IconBitmap 256
$preview.Save((Join-Path $PSScriptRoot 'edaha.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$preview.Dispose()

"wrote $out ($((Get-Item $out).Length) bytes, sizes: $($sizes -join ', '))"
