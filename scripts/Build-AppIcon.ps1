[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$projectRoot = Split-Path -Parent $PSScriptRoot
$svgPath = Join-Path $projectRoot 'src\OneApp\Assets\OneApp.svg'
$iconPath = Join-Path $projectRoot 'src\OneApp\Assets\OneApp.ico'
$timestamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss-fff'
$workRoot = Join-Path $projectRoot "artifacts\icon-build-$timestamp"

if (-not (Test-Path -LiteralPath $svgPath -PathType Leaf)) {
    throw "Icon source was not found: $svgPath"
}

New-Item -ItemType Directory -Path $workRoot -Force | Out-Null

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = foreach ($size in $sizes) {
    $pngPath = Join-Path $workRoot "OneApp-$size.png"
    $scale = $size / 256.0
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.Clear([System.Drawing.Color]::Transparent)

        $background = [System.Drawing.Drawing2D.GraphicsPath]::new()
        try {
            $left = 10 * $scale
            $top = 10 * $scale
            $width = 236 * $scale
            $height = 236 * $scale
            $diameter = 116 * $scale
            $background.AddArc($left, $top, $diameter, $diameter, 180, 90)
            $background.AddArc($left + $width - $diameter, $top, $diameter, $diameter, 270, 90)
            $background.AddArc($left + $width - $diameter, $top + $height - $diameter, $diameter, $diameter, 0, 90)
            $background.AddArc($left, $top + $height - $diameter, $diameter, $diameter, 90, 90)
            $background.CloseFigure()
            $backgroundBrush = [System.Drawing.SolidBrush]::new(
                [System.Drawing.ColorTranslator]::FromHtml('#111722'))
            try {
                $graphics.FillPath($backgroundBrush, $background)
            }
            finally {
                $backgroundBrush.Dispose()
            }
        }
        finally {
            $background.Dispose()
        }

        $arcBox = [System.Drawing.RectangleF]::new(
            54 * $scale,
            54 * $scale,
            148 * $scale,
            148 * $scale)
        $strokeWidth = [Math]::Max(1.4, 38 * $scale)
        foreach ($arc in @(
            @{ Color = '#ff6824'; Start = 210 },
            @{ Color = '#ff3b47'; Start = 330 },
            @{ Color = '#dfefff'; Start = 90 }
        )) {
            $pen = [System.Drawing.Pen]::new(
                [System.Drawing.ColorTranslator]::FromHtml($arc.Color),
                [single]$strokeWidth)
            try {
                $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Flat
                $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Flat
                $graphics.DrawArc($pen, $arcBox, [single]$arc.Start, [single]120)
            }
            finally {
                $pen.Dispose()
            }
        }

        $centerBrush = [System.Drawing.SolidBrush]::new(
            [System.Drawing.ColorTranslator]::FromHtml('#111722'))
        $dotBrush = [System.Drawing.SolidBrush]::new(
            [System.Drawing.ColorTranslator]::FromHtml('#f5f7fa'))
        try {
            $graphics.FillEllipse($centerBrush, 90 * $scale, 90 * $scale, 76 * $scale, 76 * $scale)
            $graphics.FillEllipse($dotBrush, 120 * $scale, 120 * $scale, 16 * $scale, 16 * $scale)
        }
        finally {
            $centerBrush.Dispose()
            $dotBrush.Dispose()
        }

        $bitmap.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }

    [PSCustomObject]@{
        Size = $size
        Bytes = [System.IO.File]::ReadAllBytes($pngPath)
    }
}

# Every image exists now, so a failure above leaves the current icon in place.
if (Test-Path -LiteralPath $iconPath -PathType Leaf) {
    $previousIcon = Join-Path $workRoot 'previous-OneApp.ico'
    Move-Item -LiteralPath $iconPath -Destination $previousIcon
}

$stream = [System.IO.File]::Open($iconPath, [System.IO.FileMode]::CreateNew)
$writer = [System.IO.BinaryWriter]::new($stream)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$images.Count)

    $dataOffset = 6 + (16 * $images.Count)
    foreach ($image in $images) {
        $dimension = if ($image.Size -eq 256) { 0 } else { $image.Size }
        $writer.Write([byte]$dimension)
        $writer.Write([byte]$dimension)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$image.Bytes.Length)
        $writer.Write([uint32]$dataOffset)
        $dataOffset += $image.Bytes.Length
    }

    foreach ($image in $images) {
        $writer.Write($image.Bytes)
    }
}
finally {
    $writer.Dispose()
    $stream.Dispose()
}

Write-Output "Created $iconPath"
Write-Output "Rendered source sizes preserved at $workRoot"
