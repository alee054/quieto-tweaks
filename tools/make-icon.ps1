# Disegna l'icona originale di Quieto e la salva come .ico (piu' dimensioni).
# Uso: powershell -NoProfile -File make-icon.ps1 <percorso-uscita.ico>
param([Parameter(Mandatory)][string]$Out)
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Fondo: quadrato arrotondato con sfumatura verde scuro -> menta
    $r = [single]($s * 0.22); $d = $r * 2; $w = [single]($s - 1)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90); $path.AddArc(0, $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new($s, $s)),
        ([System.Drawing.Color]::FromArgb(255, 18, 59, 49)), ([System.Drawing.Color]::FromArgb(255, 91, 214, 176))
    $g.FillPath($grad, $path)

    # Cerchio chiaro
    $pw = [single][Math]::Max(1.5, $s * 0.075)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(240, 236, 255, 248)), $pw
    $m = [single]($s * 0.2)
    $g.DrawEllipse($pen, $m, $m, $s - 2 * $m, $s - 2 * $m)

    # Onda calma al centro
    $wave = New-Object System.Drawing.Drawing2D.GraphicsPath
    $cy = [single]($s * 0.52); $a = [single]($s * 0.07)
    $x0 = [single]($s * 0.33); $x1 = [single]($s * 0.5); $x2 = [single]($s * 0.67)
    $wave.AddBezier($x0, $cy, [single]($x0 + $s * 0.06), [single]($cy - $a), [single]($x1 - $s * 0.06), [single]($cy - $a), $x1, $cy)
    $wave.AddBezier($x1, $cy, [single]($x1 + $s * 0.06), [single]($cy + $a), [single]($x2 - $s * 0.06), [single]($cy + $a), $x2, $cy)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawPath($pen, $wave)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = $sizes | ForEach-Object { , (New-Frame $_) }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $frames[$i].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset); $offset += $len
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Close()
"Icona scritta: $Out"
