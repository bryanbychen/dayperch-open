# SPDX-License-Identifier: Apache-2.0
# Original vector geometry for the app's Windows icon. Run with PowerShell 7 on Windows.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore,WindowsBase
$images = foreach ($size in @(16,24,32,48,64,128,256)) {
    $visual=[Windows.Media.DrawingVisual]::new()
    $ctx=$visual.RenderOpen()
    $ctx.PushTransform([Windows.Media.ScaleTransform]::new($size/64.0,$size/64.0))
    $brush=[Windows.Media.BrushConverter]::new()
    $teal=$brush.ConvertFromString('#09665E')
    $ivory=$brush.ConvertFromString('#F5FCF9')
    $mint=$brush.ConvertFromString('#8AE3C8')
    $ctx.DrawRoundedRectangle($teal,$null,[Windows.Rect]::new(0,0,64,64),15,15)
    $ctx.DrawRoundedRectangle($ivory,$null,[Windows.Rect]::new(11,16,42,37),7,7)
    $ctx.DrawRoundedRectangle($mint,$null,[Windows.Rect]::new(19,10,5,13),2.5,2.5)
    $ctx.DrawRoundedRectangle($mint,$null,[Windows.Rect]::new(40,10,5,13),2.5,2.5)
    $ctx.DrawGeometry($teal,$null,[Windows.Media.Geometry]::Parse('M 20,42 C 23,28 33,27 45,28 C 44,39 36,48 24,44 L 36,34 Z'))
    $ctx.Pop()
    $ctx.Close()
    $bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $bytes=[IO.MemoryStream]::new()
    $encoder.Save($bytes)
    [PSCustomObject]@{Width=$size % 256;Data=$bytes.ToArray()}
    $bytes.Dispose()
}
$dest=Join-Path $PSScriptRoot '../src/Dayperch.App/Dayperch.ico'
$writer=[IO.BinaryWriter]::new([IO.File]::Create($dest))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$images.Count)
    $offset=6+16*$images.Count
    foreach ($img in $images) {
        $writer.Write([byte]$img.Width)
        $writer.Write([byte]$img.Width)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$img.Data.Length)
        $writer.Write([int]$offset)
        $offset+=$img.Data.Length
    }
    foreach ($img in $images) { $writer.Write([byte[]]$img.Data) }
} finally { $writer.Dispose() }
