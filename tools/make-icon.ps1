# Draws the Forest Focus icon (a sage sprout on a deep-forest circle) and writes a multi-size .ico.
param([Parameter(Mandatory)][string]$Out)
Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $f = $s / 64.0
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s),
        [System.Drawing.ColorTranslator]::FromHtml('#24453A'), [System.Drawing.ColorTranslator]::FromHtml('#142820'))
    $g.FillEllipse($bg, 1 * $f, 1 * $f, 62 * $f, 62 * $f)
    $ring = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml('#A7D39F')), ([Math]::Max(1, 2.2 * $f))
    $g.DrawArc($ring, 4 * $f, 4 * $f, 56 * $f, 56 * $f, -90, 250)
    $stem = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml('#C8E6BA')), ([Math]::Max(1.2, 3.2 * $f))
    $stem.StartCap = 'Round'; $stem.EndCap = 'Round'
    $g.DrawBezier($stem, 32 * $f, 50 * $f, 31 * $f, 42 * $f, 30 * $f, 36 * $f, 32 * $f, 27 * $f)
    $leafL = New-Object System.Drawing.Drawing2D.GraphicsPath
    $leafL.AddBezier(32 * $f, 33 * $f, 26 * $f, 22 * $f, 16 * $f, 22 * $f, 13 * $f, 24 * $f)
    $leafL.AddBezier(13 * $f, 24 * $f, 15 * $f, 33 * $f, 24 * $f, 37 * $f, 32 * $f, 33 * $f)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#A7D39F'))), $leafL)
    $leafR = New-Object System.Drawing.Drawing2D.GraphicsPath
    $leafR.AddBezier(32 * $f, 29 * $f, 37 * $f, 16 * $f, 47 * $f, 13 * $f, 52 * $f, 15 * $f)
    $leafR.AddBezier(52 * $f, 15 * $f, 50 * $f, 26 * $f, 41 * $f, 32 * $f, 32 * $f, 29 * $f)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#C8E6BA'))), $leafR)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#E3C98B'))), 29.5 * $f, 47.5 * $f, 5 * $f, 5 * $f)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}
$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$pngs[$i].Length); $w.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush(); $fs.Close()
