# PromptForge Studio - Vector-First Brand Asset Generator (PS 5.1 & PS 7 compatible)
# Generates:
#   1. assets/branding/app.ico (7-frame PNG-compressed ICO: 16, 24, 32, 48, 64, 128, 256)
#   2. assets/branding/logo-256.png & logo-512.png
#   3. installer/assets/wizard-banner-100/150/200.bmp (164x314, 246x471, 328x628)
#   4. installer/assets/wizard-small-100/150/200.bmp (55x58, 83x87, 110x116)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$repoRoot = Split-Path -Parent $PSScriptRoot
$brandDir = Join-Path $repoRoot "assets\branding"
$installerAssetsDir = Join-Path $repoRoot "installer\assets"

New-Item -ItemType Directory -Force -Path $brandDir | Out-Null
New-Item -ItemType Directory -Force -Path $installerAssetsDir | Out-Null

function New-RoundedRectPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $R * 2.0
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-LogoMark {
    param(
        [System.Drawing.Graphics]$G,
        [float]$OriginX,
        [float]$OriginY,
        [float]$Size
    )

    $s = $Size / 64.0
    $G.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $G.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

    # Dark rounded squircle background (#0D1117) + border (#30363D)
    $bgPath = New-RoundedRectPath ($OriginX + 2 * $s) ($OriginY + 2 * $s) (60 * $s) (60 * $s) (14 * $s)
    $bgBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 13, 17, 23))
    $G.FillPath($bgBrush, $bgPath)

    $borderPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 48, 54, 61), [Math]::Max(1.0, 2.0 * $s))
    $G.DrawPath($borderPen, $bgPath)

    # Hexagonal frame with linear gradient (#60A5FA -> #3B82F6)
    $hexPts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($OriginX + 32 * $s), ($OriginY + 9 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 52 * $s), ($OriginY + 20.5 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 52 * $s), ($OriginY + 43.5 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 32 * $s), ($OriginY + 55 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 12 * $s), ($OriginY + 43.5 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 12 * $s), ($OriginY + 20.5 * $s))
    )
    $gradBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF ($OriginX + 10 * $s), ($OriginY + 8 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 54 * $s), ($OriginY + 56 * $s)),
        [System.Drawing.Color]::FromArgb(255, 96, 165, 250),
        [System.Drawing.Color]::FromArgb(255, 59, 130, 246)
    )
    $hexPen = New-Object System.Drawing.Pen ($gradBrush, [Math]::Max(1.4, 4.0 * $s))
    $hexPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $G.DrawPolygon($hexPen, $hexPts)

    # Command Prompt Chevron > (#E6EDF3)
    $chevPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 230, 237, 243), [Math]::Max(1.5, 4.5 * $s))
    $chevPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $chevPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $chevPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $chevPts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($OriginX + 22 * $s), ($OriginY + 25 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 31 * $s), ($OriginY + 32 * $s)),
        (New-Object System.Drawing.PointF ($OriginX + 22 * $s), ($OriginY + 39 * $s))
    )
    $G.DrawLines($chevPen, $chevPts)

    # Prompt Underscore _ (#60A5FA)
    $underPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 96, 165, 250), [Math]::Max(1.5, 4.5 * $s))
    $underPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $underPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $G.DrawLine($underPen, ($OriginX + 34 * $s), ($OriginY + 39 * $s), ($OriginX + 43 * $s), ($OriginY + 39 * $s))

    $underPen.Dispose()
    $chevPen.Dispose()
    $hexPen.Dispose()
    $gradBrush.Dispose()
    $borderPen.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
}

function Render-LogoPngBytes {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-LogoMark -G $g -OriginX 0 -OriginY 0 -Size $Size
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $bytes = $ms.ToArray()
    $ms.Dispose()
    return ,$bytes
}

Write-Host "[brand] Generating multi-frame app.ico (16, 24, 32, 48, 64, 128, 256px)..." -ForegroundColor Cyan
$icoSizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($sz in $icoSizes) {
    $frames += ,@($sz, (Render-LogoPngBytes -Size $sz))
}

$icoPath = Join-Path $brandDir "app.ico"
$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
# ICONDIR header: reserved=0, type=1 (ICO), count=7
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$frames.Count)

$offset = 6 + (16 * $frames.Count)
foreach ($f in $frames) {
    $sz = [int]$f[0]
    $data = [byte[]]$f[1]
    $dimByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($dimByte)        # Width
    $bw.Write($dimByte)        # Height
    $bw.Write([byte]0)         # ColorCount
    $bw.Write([byte]0)         # Reserved
    $bw.Write([UInt16]1)       # Planes
    $bw.Write([UInt16]32)      # BitCount
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) {
    $bw.Write([byte[]]$f[1])
}
$bw.Dispose()
$fs.Dispose()

Write-Host "[brand] Generating logo-256.png and logo-512.png..." -ForegroundColor Cyan
[System.IO.File]::WriteAllBytes((Join-Path $brandDir "logo-256.png"), (Render-LogoPngBytes -Size 256))
[System.IO.File]::WriteAllBytes((Join-Path $brandDir "logo-512.png"), (Render-LogoPngBytes -Size 512))

function Save-WizardBannerBmp {
    param([string]$OutPath, [int]$Width, [int]$Height)
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias

    # Dark Elevation gradient (#0D1117 -> #161B22)
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)),
        [System.Drawing.Color]::FromArgb(255, 13, 17, 23),
        [System.Drawing.Color]::FromArgb(255, 22, 27, 34),
        90.0
    )
    $g.FillRectangle($bgBrush, 0, 0, $Width, $Height)

    # Subtle accent bar on left edge (#3B82F6)
    $accentBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 59, 130, 246))
    $barW = [Math]::Max(3, [int]($Width * 0.025))
    $g.FillRectangle($accentBrush, 0, 0, $barW, $Height)

    # Centered Logo Mark in upper half
    $logoSize = [float]([Math]::Round($Width * 0.56))
    $lx = ($Width - $logoSize) / 2.0
    $ly = $Height * 0.16
    Draw-LogoMark -G $g -OriginX $lx -OriginY $ly -Size $logoSize

    # Subtle decorative horizontal rules
    $rulePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 48, 54, 61), [Math]::Max(1.0, $Width / 164.0))
    $ruleY = $ly + $logoSize + ($Height * 0.08)
    $g.DrawLine($rulePen, ($Width * 0.18), $ruleY, ($Width * 0.82), $ruleY)

    # Crisp label
    $fontSize = [float]([Math]::Max(9, $Width * 0.075))
    $font = New-Object System.Drawing.Font("Segoe UI", $fontSize, [System.Drawing.FontStyle]::Bold)
    $textBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 230, 237, 243))
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $g.DrawString("PromptForge", $font, $textBrush, (New-Object System.Drawing.PointF ($Width / 2.0), ($ruleY + $Height * 0.05)), $sf)

    $subFont = New-Object System.Drawing.Font("Segoe UI", [float]([Math]::Max(7.5, $Width * 0.055)), [System.Drawing.FontStyle]::Regular)
    $mutedBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 139, 148, 158))
    $g.DrawString("STUDIO", $subFont, $mutedBrush, (New-Object System.Drawing.PointF ($Width / 2.0), ($ruleY + $Height * 0.13)), $sf)

    $sf.Dispose(); $mutedBrush.Dispose(); $subFont.Dispose(); $textBrush.Dispose(); $font.Dispose()
    $rulePen.Dispose(); $accentBrush.Dispose(); $bgBrush.Dispose(); $g.Dispose()
    $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}

function Save-WizardSmallBmp {
    param([string]$OutPath, [int]$Width, [int]$Height)
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 13, 17, 23))
    $logoSize = [float]([Math]::Min($Width, $Height) * 0.82)
    $lx = ($Width - $logoSize) / 2.0
    $ly = ($Height - $logoSize) / 2.0
    Draw-LogoMark -G $g -OriginX $lx -OriginY $ly -Size $logoSize
    $g.Dispose()
    $bmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}

Write-Host "[brand] Generating Inno Setup Wizard BMP assets (100%, 150%, 200% DPI)..." -ForegroundColor Cyan
Save-WizardBannerBmp -OutPath (Join-Path $installerAssetsDir "wizard-banner-100.bmp") -Width 164 -Height 314
Save-WizardBannerBmp -OutPath (Join-Path $installerAssetsDir "wizard-banner-150.bmp") -Width 246 -Height 471
Save-WizardBannerBmp -OutPath (Join-Path $installerAssetsDir "wizard-banner-200.bmp") -Width 328 -Height 628

Save-WizardSmallBmp -OutPath (Join-Path $installerAssetsDir "wizard-small-100.bmp") -Width 55 -Height 58
Save-WizardSmallBmp -OutPath (Join-Path $installerAssetsDir "wizard-small-150.bmp") -Width 83 -Height 87
Save-WizardSmallBmp -OutPath (Join-Path $installerAssetsDir "wizard-small-200.bmp") -Width 110 -Height 116

Write-Host "[OK]   Brand assets generated successfully." -ForegroundColor Green
exit 0
