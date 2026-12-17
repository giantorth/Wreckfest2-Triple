# Draw the three racing stripes used by the panel as a multi-scale Windows icon.
Add-Type -AssemblyName System.Drawing
$stream=[IO.MemoryStream]::new()
$writer=[IO.BinaryWriter]::new($stream)
$sizes=16,24,32,48,64,128,256
$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$sizes.Length)
$offset=6+16*$sizes.Length
$images=@()
foreach ($size in $sizes) {
    $bmp=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($size/64,$size/64)
    $path=[Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(0,0,26,26,180,90);$path.AddArc(38,0,26,26,270,90)
    $path.AddArc(38,38,26,26,0,90);$path.AddArc(0,38,26,26,90,90);$path.CloseFigure()
    $g.FillPath([Drawing.Brushes]::Black,$path)
    foreach($x in 6,20,34) {
        $brush=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,42,60))
        if($x -eq 34){$brush.Color=[Drawing.Color]::White}
        $g.FillPolygon($brush,[Drawing.Point[]]@([Drawing.Point]::new($x,47),[Drawing.Point]::new(($x+12),17),[Drawing.Point]::new(($x+22),17),[Drawing.Point]::new(($x+10),47)))
        $brush.Dispose()
    }
    $buf=[IO.MemoryStream]::new()
    $bmp.Save($buf,[Drawing.Imaging.ImageFormat]::Png)
    $images+=,($buf.ToArray())
    $writer.Write([byte]($size%256));$writer.Write([byte]($size%256));$writer.Write([uint16]0)
    $writer.Write([uint16]1);$writer.Write([uint16]32)
    $writer.Write([uint32]$buf.Length);$writer.Write([uint32]$offset);$offset+=$buf.Length
    $buf.Dispose();$path.Dispose();$g.Dispose();$bmp.Dispose()
}
foreach($png in $images){$writer.Write([byte[]]$png)}
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'Triple.ico'),$stream.ToArray())
$writer.Dispose();$stream.Dispose()