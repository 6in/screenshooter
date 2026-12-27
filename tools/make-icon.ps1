# Generates src/Screenshooter/Assets/app.ico (run only when changing the icon)
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\Screenshooter\Assets\app.ico'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

$images = foreach ($size in 16, 24, 32, 48, 256) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $s = $size / 32.0
    $g.ScaleTransform($s, $s)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(1, 1, 10, 10, 180, 90); $path.AddArc(21, 1, 10, 10, 270, 90)
    $path.AddArc(21, 21, 10, 10, 0, 90); $path.AddArc(1, 21, 10, 10, 90, 90); $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(31, 95, 191))), $path)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 2.6
    $g.DrawLines($pen, [System.Drawing.PointF[]]@('7,12', '7,7', '12,7' | ForEach-Object { $p = $_ -split ','; New-Object System.Drawing.PointF $p[0], $p[1] }))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@('20,7', '25,7', '25,12' | ForEach-Object { $p = $_ -split ','; New-Object System.Drawing.PointF $p[0], $p[1] }))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@('7,20', '7,25', '12,25' | ForEach-Object { $p = $_ -split ','; New-Object System.Drawing.PointF $p[0], $p[1] }))
    $g.DrawLines($pen, [System.Drawing.PointF[]]@('25,20', '25,25', '20,25' | ForEach-Object { $p = $_ -split ','; New-Object System.Drawing.PointF $p[0], $p[1] }))
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 196, 61))), 11.5, 11.5, 9, 9)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $ms.ToArray() }
}

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($i in $images) {
    $dim = if ($i.Size -eq 256) { 0 } else { $i.Size }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write([byte[]]$i.Bytes) }
$w.Close()
