# Render the path-only SVG into a multiresolution PNG-based Windows icon.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
[xml]$svg = Get-Content (Join-Path $PSScriptRoot 'Blink.svg') -Raw -Encoding UTF8
$sizes = 16,20,24,32,40,48,64,96,128,256
$data = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($data)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
$images = foreach ($size in $sizes) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    $context.PushTransform([Windows.Media.ScaleTransform]::new($size / 256, $size / 256))
    foreach($p in $svg.svg.path) {
        $color = [Windows.Media.ColorConverter]::ConvertFromString($p.fill)
        $context.DrawGeometry([Windows.Media.SolidColorBrush]::new($color), $null, [Windows.Media.Geometry]::Parse($p.d))
    }
    $context.Pop()
    $context.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $buffer = [IO.MemoryStream]::new()
    $png.Save($buffer)
    $writer.Write([byte]($size % 256))
    $writer.Write([byte]($size % 256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$buffer.Length)
    $writer.Write([uint32]$offset)
    $offset += $buffer.Length
    ,$buffer.ToArray()
    $buffer.Dispose()
}
foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
$writer.Close()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\Prototype\Blink.ico'),$data.ToArray())
