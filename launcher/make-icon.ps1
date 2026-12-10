# Draws the BRA VIce icon (an italic "VI" on a Leonida sunset square) and writes it as a
# multi-size .ico. The repository keeps no binary files, so the build makes the icon from this.
#   powershell -ExecutionPolicy Bypass -File launcher\make-icon.ps1 -Out launcher\app.ico
param([string]$Out = (Join-Path $PSScriptRoot 'app.ico'), [string]$Preview = '')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-VIIcon([int]$s) {
    $b = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'
    $r = [single]($s * 0.22); $m = [single]([Math]::Max(1, $s * 0.03)); $w = [single]($s - 2 * $m); $d = 2 * $r
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, $d, $d, 180, 90); $path.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $path.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $path.AddArc($m, $m + $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF $m, $m, $w, $w
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::Black), ([System.Drawing.Color]::White), ([single]60)
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = @([System.Drawing.Color]::FromArgb(60, 18, 130), [System.Drawing.Color]::FromArgb(255, 60, 150), [System.Drawing.Color]::FromArgb(255, 160, 60))
    $blend.Positions = @([single]0, [single]0.55, [single]1)
    $grad.InterpolationColors = $blend
    $g.FillPath($grad, $path)
    if ($s -ge 48) {
        # Retro sun bands across the lower part.
        $g.SetClip($path)
        $band = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 255, 255, 255))
        for ($i = 0; $i -lt 4; $i++) { $g.FillRectangle($band, 0, [single]($s * (0.70 + $i * 0.065)), $s, [single]([Math]::Max(1, $s * (0.012 + $i * 0.006)))) }
        $g.ResetClip()
    }
    $font = New-Object System.Drawing.Font 'Segoe UI Black', ([single]($s * 0.50)), ([System.Drawing.FontStyle]::Italic), ([System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
    $text = New-Object System.Drawing.RectangleF ([single](-$s * 0.075)), ([single]0), $s, $s
    $shadow = New-Object System.Drawing.RectangleF ([single]($text.X + $s * 0.03)), ([single]($s * 0.035)), $s, $s
    $g.DrawString('VI', $font, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(120, 30, 0, 60))), $shadow, $fmt)
    $g.DrawString('VI', $font, [System.Drawing.Brushes]::White, $text, $fmt)
    if ($s -ge 32) { $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 255, 255, 255)), ([single][Math]::Max(1, $s * 0.012))), $path) }
    $g.Dispose()
    return $b
}

$sizes = 256, 64, 48, 32, 24, 16
$pngs = foreach ($s in $sizes) {
    $bm = New-VIIcon $s
    $ms = New-Object IO.MemoryStream
    $bm.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($Preview -and $s -eq 256) { $bm.Save($Preview) }
    $bm.Dispose()
    , $ms.ToArray()
}
# ICO: a header, one entry per size, then each image (PNG-compressed, as Windows Vista and later read).
$fs = [IO.File]::Create($Out)
$bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$len); $bw.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
Write-Host "Icon written: $Out"
