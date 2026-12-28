# PromptForge Studio - Portable ZIP Packaging Helper (Self-Contained win-x64)
# For full installer releases (Inno Setup + latest.json + SBOM), use release.bat / scripts/release.ps1.
param(
    [string]$Version = "1.0.1",
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot "artifacts\release\$Version"
}

$publishDir = Join-Path $OutputRoot "win-x64"
$zipPath = Join-Path $OutputRoot "PromptForgeStudio-$Version-win-x64-portable.zip"
$appProj = Join-Path $repoRoot "src\PromptForge.App\PromptForge.App.csproj"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " PromptForge Studio - Portable Packaging ($Version | win-x64)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "`n[1/2] Publishing Self-Contained WinUI 3 Unpackaged (win-x64)..." -ForegroundColor Cyan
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

$requiredStaticAssets = @(
    "PromptForge.App.exe",
    "app.ico",
    "Assets\WebView\index.html",
    "Assets\WebView\viewer.js",
    "Assets\WebView\viewer.css",
    "Strings\vi-VN\Resources.resw",
    "Strings\en-US\Resources.resw"
)
foreach ($rel in $requiredStaticAssets) {
    if (-not (Test-Path (Join-Path $publishDir $rel))) {
        Write-Host "[FAIL] Missing required static asset in publish output: $rel" -ForegroundColor Red
        exit 1
    }
}
Write-Host "[OK]   Static assets verified in $publishDir" -ForegroundColor Green

Write-Host "`n[2/2] Creating Portable ZIP Archive..." -ForegroundColor Cyan
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$publishDir\*" -DestinationPath $zipPath -CompressionLevel Optimal
Write-Host "[OK]   Portable archive created: $zipPath" -ForegroundColor Green
exit 0
