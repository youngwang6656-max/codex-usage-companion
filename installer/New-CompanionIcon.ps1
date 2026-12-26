# Optional design source for the multi-resolution Windows icon.
# Run in Windows PowerShell with -STA. Normal builds use the checked-in .ico.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'src\CodexUsageCompanion\Companion.ico'
$brush = [Windows.Media.BrushConverter]::new()
$frames = @()
$sizes = @(16,20,24,32,40,48,64,96,128,256)
foreach ($size in $sizes) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $drawing.PushTransform([Windows.Media.ScaleTransform]::new($size / 64, $size / 64))
    $drawing.DrawRoundedRectangle($brush.ConvertFromString('#38383F'), $null,
        [Windows.Rect]::new(1,1,62,62), 15, 15)
    $drawing.DrawRoundedRectangle($brush.ConvertFromString('#19191D'), $null,
        [Windows.Rect]::new(2.5,2.5,59,59), 13.5, 13.5)
    $pen = [Windows.Media.Pen]::new($brush.ConvertFromString('#F0F0F2'), 5)
    $pen.StartLineCap = $pen.EndLineCap = 'Round'
    $pen.LineJoin = 'Round'
    $drawing.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse('M 17,16 L 26,24 L 17,32 M 33,32 L 46,32'))
    $drawing.DrawRoundedRectangle($brush.ConvertFromString('#54545D'), $null,
        [Windows.Rect]::new(13,42,38,7), 3.5, 3.5)
    $drawing.DrawRoundedRectangle($brush.ConvertFromString('#70D89A'), $null,
        [Windows.Rect]::new(13,42,25,7), 3.5, 3.5)
    $drawing.Pop()
    $drawing.Close()
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $bytes = [IO.MemoryStream]::new()
    $encoder.Save($bytes)
    $frames += ,$bytes.ToArray()
    $bytes.Dispose()
}

$writer = [IO.BinaryWriter]::new([IO.File]::Create($target))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $dimension = [byte]($sizes[$i] % 256)
        $writer.Write($dimension)
        $writer.Write($dimension)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frames[$i].Length)
        $writer.Write([uint32]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
} finally { $writer.Dispose() }
