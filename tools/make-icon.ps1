# Generates app.ico (a small rings-chart icon) next to the project file.
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) 'app.ico'
$sizes = 16, 24, 32, 48, 64, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $m = [Math]::Max(1, $s * 0.04)
    $rings = @(
        @{ r = 1.00; segs = @(@(-90, 150, '#E5A50A'), @(60, 90, '#33D17A'), @(150, 70, '#3584E4'), @(220, 50, '#C061CB')) },
        @{ r = 0.70; segs = @(@(-90, 200, '#F6D32D'), @(110, 100, '#62A0EA'), @(210, 60, '#DC8ADD')) }
    )
    foreach ($ring in $rings) {
        $d = ($s - 2 * $m) * $ring.r
        $o = ($s - $d) / 2
        foreach ($seg in $ring.segs) {
            $b = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml($seg[2]))
            $g.FillPie($b, [single]$o, [single]$o, [single]$d, [single]$d, [single]$seg[0], [single]$seg[1])
            $b.Dispose()
        }
        $pw = [Math]::Max(1, $s / 48)
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), $pw
        foreach ($seg in $ring.segs) {
            $a = $seg[0] * [Math]::PI / 180
            $g.DrawLine($pen, [single]($s / 2), [single]($s / 2), [single]($s / 2 + [Math]::Cos($a) * $d / 2), [single]($s / 2 + [Math]::Sin($a) * $d / 2))
        }
        $g.DrawEllipse($pen, [single]$o, [single]$o, [single]$d, [single]$d)
        $pen.Dispose()
    }
    $d = ($s - 2 * $m) * 0.38
    $o = ($s - $d) / 2
    $b = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#3D3846'))
    $g.FillEllipse($b, [single]$o, [single]$o, [single]$d, [single]$d)
    $b.Dispose(); $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; if ($s -ge 256) { $s = 0 }
    $bw.Write([byte]$s); $bw.Write([byte]$s); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
"Wrote $out"
