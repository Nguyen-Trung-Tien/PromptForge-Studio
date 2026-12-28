# PromptForge Studio - Release Packaging Script (Self-Contained win-x64 + Portable ZIP + Velopack Ready)
# No signing certificates or secrets are hardcoded in this script.
param(
    [string]$Version = "1.0.0",
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot "artifacts\release\$Version"
}

$publishDir = Join-Path $OutputRoot "win-x64"
$zipPath = Join-Path $OutputRoot "PromptForgeStudio-$Version-win-x64-portable.zip"
$velopackDir = Join-Path $OutputRoot "velopack"
$appProj = Join-Path $repoRoot "src\PromptForge.App\PromptForge.App.csproj"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " PromptForge Studio - Release Packaging ($Version | win-x64)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "`n[1/3] Publishing Self-Contained WinUI 3 Unpackaged (win-x64)..." -ForegroundColor Cyan
& dotnet publish $appProj `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    /p:Platform=x64 `
    /p:WindowsPackageType=None `
    /p:WindowsAppSDKSelfContained=true `
    /p:Version=$Version `
    /p:TreatWarningsAsErrors=true `
    --output $publishDir

if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] dotnet publish failed." -ForegroundColor Red
    exit 1
}

# Verify static assets exist alongside AppContext.BaseDirectory
$requiredStaticAssets = @(
    "PromptForge.App.exe",
    "Assets\WebView\index.html",
    "Assets\WebView\viewer.js",
    "Assets\WebView\viewer.css",
    "Strings\vi-VN\Resources.resw",
    "Strings\en-US\Resources.resw"
)
foreach ($rel in $requiredStaticAssets) {
    $full = Join-Path $publishDir $rel
    if (-not (Test-Path $full)) {
        Write-Host "[FAIL] Missing required static asset in publish output: $rel" -ForegroundColor Red
        exit 1
    }
}
Write-Host "[OK]   Static assets verified in $publishDir" -ForegroundColor Green

Write-Host "`n[2/3] Creating Portable ZIP Archive..." -ForegroundColor Cyan
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
Write-Host "[OK]   Portable archive created: $zipPath" -ForegroundColor Green

Write-Host "`n[3/3] Velopack Packaging Check..." -ForegroundColor Cyan
$vpk = Get-Command vpk -ErrorAction SilentlyContinue
if ($vpk) {
    New-Item -ItemType Directory -Force -Path $velopackDir | Out-Null
    & vpk pack `
        --packId PromptForgeStudio `
        --packVersion $Version `
        --packDir $publishDir `
        --mainExe PromptForge.App.exe `
        --outputDir $velopackDir
    if ($LASTEXITCODE -ne 0) {
        Write-Host "[FAIL] Velopack pack failed." -ForegroundColor Red
        exit 1
    }
    Write-Host "[OK]   Velopack release packages generated in $velopackDir" -ForegroundColor Green
}
else {
    Write-Host "[INFO] 'vpk' CLI not installed locally. Staging directory is ready for Velopack CI:" -ForegroundColor Yellow
    Write-Host "       vpk pack --packId PromptForgeStudio --packVersion $Version --packDir `"$publishDir`" --mainExe PromptForge.App.exe --outputDir `"$velopackDir`"" -ForegroundColor Yellow
}

Write-Host "`n============================================================" -ForegroundColor Green
Write-Host " PACKAGING COMPLETE: $OutputRoot" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
exit 0
