# Regenerates src\ControlDeck.App\app.ico (same design as the tray icon).
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\ControlDeck.App\app.ico'
$sizes = 16, 24, 32, 48, 64, 256
$images = foreach ($s in $sizes) {
  $bmp = New-Object Drawing.Bitmap $s, $s
  $g = [Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'
  $g.Clear([Drawing.Color]::Transparent)
  $k = $s / 32.0
  $back = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(24, 24, 27))
  $light = [Drawing.Color]::FromArgb(244, 244, 245)
  $ring = New-Object Drawing.Pen $light, (3 * $k)
  $dot = New-Object Drawing.SolidBrush $light
  $g.FillEllipse($back, 1 * $k, 1 * $k, 30 * $k, 30 * $k)
  $g.DrawArc($ring, 8 * $k, 8 * $k, 16 * $k, 16 * $k, 40, 280)
  $g.FillEllipse($dot, 14 * $k, 14 * $k, 4 * $k, 4 * $k)
  $g.Dispose()
  $ms = New-Object IO.MemoryStream
  $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  , $ms.ToArray()
}
$fs = [IO.File]::Create($out); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
  $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
  $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Dispose(); $fs.Dispose()
"Wrote $out"
