# Draws src\hallow.ico (the app icon): a small two-bay NAS box with its drive lights, in periwinkle on the Hallow dark tile.
# Run once; the .ico is committed.
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90); $p.AddArc($x + $w - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $p.AddArc($x + $w - 2 * $r, $y + $h - 2 * $r, 2 * $r, 2 * $r, 0, 90); $p.AddArc($x, $y + $h - 2 * $r, 2 * $r, 2 * $r, 90, 90); $p.CloseFigure(); $p
}
$pngs = foreach ($s in $sizes) {
    $b = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)
    $w = [single]($s - 1)
    $dark = [Drawing.Color]::FromArgb(0x21, 0x1B, 0x2A)
    $g.FillPath((New-Object Drawing.SolidBrush $dark), (RoundRect 0 0 $w $w ([single]($s * 0.22))))
    $peri = [Drawing.Color]::FromArgb(0x8C, 0x9E, 0xFF); $deep = [Drawing.Color]::FromArgb(0x5A, 0x6F, 0xD6); $green = [Drawing.Color]::FromArgb(0x6E, 0xD2, 0x8C)
    # the box
    $bx = [single]($s * 0.24); $by = [single]($s * 0.18); $bw = [single]($s * 0.52); $bh = [single]($s * 0.64)
    $pen = New-Object Drawing.Pen $peri, ([single][Math]::Max(1.2, $s * 0.07))
    $g.DrawPath($pen, (RoundRect $bx $by $bw $bh ([single]($s * 0.08))))
    # two drive bays
    $bay = New-Object Drawing.SolidBrush $deep
    $ix = [single]($bx + $s * 0.09); $iw = [single]($bw - $s * 0.18); $ih = [single]($s * 0.12)
    foreach ($k in 0, 1) {
        $iy = [single]($by + $s * 0.11 + $k * $s * 0.19)
        $g.FillPath($bay, (RoundRect $ix $iy $iw $ih ([single][Math]::Max(0.5, $s * 0.03))))
        if ($s -ge 20) {
            $d = [single][Math]::Max(1.5, $s * 0.06)
            $g.FillEllipse((New-Object Drawing.SolidBrush $green), [single]($ix + $iw - $d * 1.6), [single]($iy + ($ih - $d) / 2), $d, $d)
        }
    }
    # the power light at the bottom
    $pd = [single][Math]::Max(1.5, $s * 0.07)
    $g.FillEllipse((New-Object Drawing.SolidBrush $peri), [single]($s / 2 - $pd / 2), [single]($by + $bh - $s * 0.15), $pd, $pd)
    $g.Dispose(); $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray()
}
$out = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter $out
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$dest = Join-Path $PSScriptRoot '..\src\hallow.ico'
[IO.File]::WriteAllBytes($dest, $out.ToArray())
"Wrote $dest"
