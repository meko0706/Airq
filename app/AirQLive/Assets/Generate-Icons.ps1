# Rebuild the original AirQ app artwork without fonts, downloads, or external tools.
param([string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
[void][System.IO.Directory]::CreateDirectory($OutputDirectory)

function New-AirQBitmap([int]$Size) {
    $large = [System.Drawing.Bitmap]::new($Size * 4, $Size * 4)
    $canvas = [System.Drawing.Graphics]::FromImage($large)
    $canvas.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $canvas.Clear([System.Drawing.Color]::Transparent)
    $canvas.ScaleTransform($Size * 4 / 256.0, $Size * 4 / 256.0)

    $tile = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $tile.AddArc(8, 8, 108, 108, 180, 90)
    $tile.AddArc(140, 8, 108, 108, 270, 90)
    $tile.AddArc(140, 140, 108, 108, 0, 90)
    $tile.AddArc(8, 140, 108, 108, 90, 90)
    $tile.CloseFigure()
    $fill = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.Point]::new(30, 20), [System.Drawing.Point]::new(220, 240),
        [System.Drawing.ColorTranslator]::FromHtml('#163341'),
        [System.Drawing.ColorTranslator]::FromHtml('#0A1724'))
    $canvas.FillPath($fill, $tile)
    $edge = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#2C4B59'), 2)
    $canvas.DrawPath($edge, $tile)

    $wind = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $wind.StartFigure()
    $wind.AddLine(57, 84, 139, 84)
    $wind.AddBezier(139, 84, 169, 84, 168, 46, 139, 55)
    $wind.StartFigure()
    $wind.AddLine(49, 126, 181, 126)
    $wind.AddBezier(181, 126, 208, 126, 208, 166, 181, 166)
    $wind.StartFigure()
    $wind.AddLine(63, 168, 110, 168)
    $wind.AddBezier(110, 168, 139, 168, 140, 207, 111, 201)
    $stroke = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml('#66E0C6'), 16)
    $stroke.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $stroke.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $stroke.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $canvas.DrawPath($stroke, $wind)
    $stroke.Dispose()
    $wind.Dispose()
    $edge.Dispose()
    $fill.Dispose()
    $tile.Dispose()
    $canvas.Dispose()

    $bitmap = [System.Drawing.Bitmap]::new($Size, $Size)
    $scaled = [System.Drawing.Graphics]::FromImage($bitmap)
    $scaled.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $scaled.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $scaled.DrawImage($large, 0, 0, $Size, $Size)
    $scaled.Dispose()
    $large.Dispose()
    return $bitmap
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = [System.Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    $bitmap = New-AirQBitmap $size
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $images.Add($stream.ToArray())
    if ($size -eq 256) { [System.IO.File]::WriteAllBytes((Join-Path $OutputDirectory 'AirQ.png'), $stream.ToArray()) }
    $bitmap.Dispose()
    $stream.Dispose()
}

$file = [System.IO.File]::Create((Join-Path $OutputDirectory 'AirQ.ico'))
$writer = [System.IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Length)
    $offset = 6 + 16 * $sizes.Length
    for ($index = 0; $index -lt $sizes.Length; $index++) {
        $dimension = if ($sizes[$index] -eq 256) { 0 } else { $sizes[$index] }
        $writer.Write([byte]$dimension)
        $writer.Write([byte]$dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$images[$index].Length)
        $writer.Write([uint32]$offset)
        $offset += $images[$index].Length
    }
    foreach ($bytes in $images) { $writer.Write($bytes) }
} finally {
    $writer.Dispose()
    $file.Dispose()
}
Write-Output "Created AirQ.ico (7 sizes) and AirQ.png in $OutputDirectory"
