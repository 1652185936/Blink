# Package the mascot masters for the Windows icon and the high-DPI window title.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
function Read-BlinkArtwork([string]$name) {
    $uri = [Uri]::new((Resolve-Path (Join-Path $PSScriptRoot $name)).Path)
    $image = [Windows.Media.Imaging.BitmapFrame]::Create($uri,
        [Windows.Media.Imaging.BitmapCreateOptions]::None,[Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    if ($image.PixelWidth -ne $image.PixelHeight) { throw "Expected square artwork: $name" }
    return $image
}
function Get-BlinkPngBytes($source, [int]$size) {
    $scale = $size / $source.PixelWidth
    $transform = [Windows.Media.ScaleTransform]::new($scale, $scale)
    $bitmap = [Windows.Media.Imaging.TransformedBitmap]::new($source, $transform)
    if ($bitmap.PixelWidth -ne $size -or $bitmap.PixelHeight -ne $size) { throw "Incorrect layer size: $size" }
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $buffer = [IO.MemoryStream]::new()
    $png.Save($buffer)
    ,$buffer.ToArray()
    $buffer.Dispose()
}
$face = Read-BlinkArtwork 'Zhazha-face.png'
$flight = Read-BlinkArtwork 'Zhazha.png'
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\Prototype\Zhazha-face.png'),(Get-BlinkPngBytes $face 96))
$sizes = 16,20,24,32,40,48,64,96,128,256
$data = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($data)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
$images = foreach ($size in $sizes) {
    $source = if ($size -le 32) { $face } else { $flight }
    $bytes = Get-BlinkPngBytes $source $size
    $writer.Write([byte]($size % 256))
    $writer.Write([byte]($size % 256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $bytes.Length
    ,$bytes
}
foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
$writer.Close()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\Prototype\Blink.ico'),$data.ToArray())
