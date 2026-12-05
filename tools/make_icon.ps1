# สร้างไอคอน USB Guard แบบ minimal: พื้นสี่เหลี่ยมมุมมนสีน้ำเงิน + โล่สีขาว + เครื่องหมายถูก
# ใช้: powershell -ExecutionPolicy Bypass -File tools\make_icon.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$out  = Join-Path $root "src\app.ico"
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$blue  = [Drawing.Color]::FromArgb(37, 99, 235)

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function Render([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    # พื้น
    $g.FillPath((New-Object Drawing.SolidBrush $blue), (RoundRect 0 0 ($s - 0.5) ($s - 0.5) ($s * 0.22)))
    # โล่
    $cx = $s / 2; $top = $s * 0.17; $bot = $s * 0.85; $hw = $s * 0.30; $sh = $s * 0.09
    $sp = New-Object Drawing.Drawing2D.GraphicsPath
    $sp.AddLine($cx, $top, ($cx + $hw), ($top + $sh))
    $sp.AddBezier(($cx + $hw), ($top + $sh), ($cx + $hw), ($bot - $s * 0.22), ($cx + $hw * 0.55), ($bot - $s * 0.07), $cx, $bot)
    $sp.AddBezier($cx, $bot, ($cx - $hw * 0.55), ($bot - $s * 0.07), ($cx - $hw), ($bot - $s * 0.22), ($cx - $hw), ($top + $sh))
    $sp.CloseFigure()
    $g.FillPath([Drawing.Brushes]::White, $sp)
    # เครื่องหมายถูก
    $pen = New-Object Drawing.Pen $blue, ([Math]::Max(1.6, $s * 0.085))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $my = $s * 0.50
    $pts = [Drawing.PointF[]]@(
        (New-Object Drawing.PointF ($cx - $s * 0.13), ($my + $s * 0.005)),
        (New-Object Drawing.PointF ($cx - $s * 0.035), ($my + $s * 0.10)),
        (New-Object Drawing.PointF ($cx + $s * 0.14), ($my - $s * 0.09)))
    $g.DrawLines($pen, $pts)
    $g.Dispose()
    return $bmp
}

# ขนาดเล็กเก็บเป็น BMP 32-bit (ให้ .NET อ่านได้), 256px เก็บเป็น PNG
function ToDib([Drawing.Bitmap]$b) {
    $s = $b.Width; $ms = New-Object IO.MemoryStream; $bw = New-Object IO.BinaryWriter $ms
    $bw.Write([uint32]40); $bw.Write([int32]$s); $bw.Write([int32]($s * 2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]0); $bw.Write([uint32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $c = $b.GetPixel($x, $y); $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A) } }
    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $bw.Write((New-Object byte[] ($maskRow * $s)))
    $bw.Flush(); return , $ms.ToArray()
}
$pngs = foreach ($s in $sizes) {
    $b = Render $s
    if ($s -ge 256) { $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Save((Join-Path $root "src\app_preview.png")); $data = $ms.ToArray() }
    else { $data = ToDib $b }
    $b.Dispose(); , $data
}
$fs = [IO.File]::Create($out); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$len); $w.Write([uint32]$offset); $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Host "สร้างไอคอนแล้ว: $out"
