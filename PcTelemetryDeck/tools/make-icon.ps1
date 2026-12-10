# Genera el icono del panel (icon.ico + PNG para la PWA).
# Uso:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1

param(
    [string]$ProjectDir = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$wwwroot = Join-Path $ProjectDir 'wwwroot'
New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null

function New-DeckBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [single]($Size / 256.0)

    # Fondo redondeado
    $r = [single](54 * $s)
    $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($Size - $d, 0, $d, $d, 270, 90)
    $path.AddArc($Size - $d, $Size - $d, $d, $d, 0, 90)
    $path.AddArc(0, $Size - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $bg = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 19, 31))
    $g.FillPath($bg, $path)

    $pad = [single](46 * $s)
    $ring = [single]($Size - 2 * $pad)
    $w = [single](19 * $s)

    # Anillo de fondo
    $track = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 30, 38, 56), $w)
    $g.DrawEllipse($track, $pad, $pad, $ring, $ring)

    # Arco cian (carga)
    $cyan = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 0, 240, 255), $w)
    $cyan.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $cyan.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($cyan, $pad, $pad, $ring, $ring, -90, 232)

    # Arco rosa
    $pink = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 255, 42, 109), $w)
    $pink.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pink.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($pink, $pad, $pad, $ring, $ring, 176, 32)

    # Punto central
    $dot = [single](38 * $s)
    $green = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 5, 255, 161))
    $g.FillEllipse($green, [single](($Size - $dot) / 2), [single](($Size - $dot) / 2), $dot, $dot)

    $g.Dispose()
    return $bmp
}

# ---- PNG para la PWA ----
foreach ($size in 512, 192) {
    $bmp = New-DeckBitmap -Size $size
    $bmp.Save((Join-Path $wwwroot "icon-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "icon-$size.png"
}

# ---- ICO multi-tamano (PNG comprimido) ----
$sizes = @(256, 128, 64, 48, 32, 16)
$entries = @()
foreach ($size in $sizes) {
    $bmp = New-DeckBitmap -Size $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    [byte[]]$png = $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()
    $entries += ,[pscustomobject]@{ Size = $size; Bytes = $png }
}

$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$entries.Count)

$offset = 6 + 16 * $entries.Count
foreach ($entry in $entries) {
    $dim = 0
    if ($entry.Size -lt 256) { $dim = $entry.Size }
    $writer.Write([byte]$dim)
    $writer.Write([byte]$dim)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$entry.Bytes.Length)
    $writer.Write([uint32]$offset)
    $offset += $entry.Bytes.Length
}
foreach ($entry in $entries) { $writer.Write([byte[]]$entry.Bytes) }
$writer.Flush()

$icoPath = Join-Path $ProjectDir 'icon.ico'
[System.IO.File]::WriteAllBytes($icoPath, $stream.ToArray())
Write-Host "icon.ico"

Copy-Item -Path (Join-Path $wwwroot 'icon-192.png') -Destination (Join-Path $wwwroot 'favicon.png') -Force
Write-Host "favicon.png"

$writer.Dispose()
$stream.Dispose()
Write-Host "Listo."
