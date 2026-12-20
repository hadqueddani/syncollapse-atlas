# Build the Windows icon directly from the same original geometry as the in-app mark.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$destination = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Atlas.Desktop\Brand'
[IO.Directory]::CreateDirectory($destination) | Out-Null
$images = [Collections.Generic.List[byte[]]]::new()
$sizes = @(16,20,24,32,40,48,64,96,128,256)
foreach ($size in $sizes) {
    $bitmap = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.ScaleTransform($size/64,$size/64)
    $rect = [Drawing.Drawing2D.GraphicsPath]::new()
    $rect.AddArc(0,0,22,22,180,90)
    $rect.AddArc(42,0,22,22,270,90)
    $rect.AddArc(42,42,22,22,0,90)
    $rect.AddArc(0,42,22,22,90,90)
    $rect.CloseFigure()
    $ink = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#111A28'))
    $graphics.FillPath($ink,$rect)
    $ink.Color = [Drawing.ColorTranslator]::FromHtml('#5CA9FF')
    function Add-AtlasPolygon([int[]]$Points) {
        $shape = [Collections.Generic.List[Drawing.PointF]]::new()
        for($i=0;$i -lt $Points.Count;$i+=2){
            $shape.Add([Drawing.PointF]::new($Points[$i],$Points[$i+1]))
        }
        $graphics.FillPolygon($ink,$shape.ToArray())
    }
    Add-AtlasPolygon @(6,51,27,10,37,10,16,51)
    Add-AtlasPolygon @(41,18,58,51,47,51,35.8,29)
    $ink.Color = [Drawing.ColorTranslator]::FromHtml('#D5E9FF')
    Add-AtlasPolygon @(22,51,32,32,42,51)
    $mem = [IO.MemoryStream]::new()
    $bitmap.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
    $images.Add($mem.ToArray())
    $graphics.Dispose()
    $bitmap.Dispose()
    $mem.Dispose()
    $rect.Dispose()
    $ink.Dispose()
}
$output = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $destination 'Atlas.ico')))
try {
    $output.Write([uint16]0)
    $output.Write([uint16]1)
    $output.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $s = [byte]($sizes[$i] % 256)
        $output.Write($s)
        $output.Write($s)
        $output.Write([uint16]0)
        $output.Write([uint16]1)
        $output.Write([uint16]32)
        $output.Write([int]$images[$i].Length)
        $output.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($bytes in $images) { $output.Write($bytes) }
} finally { $output.Dispose() }
