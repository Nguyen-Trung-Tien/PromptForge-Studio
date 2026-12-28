# PromptForge Studio - 1-Command Dev Launcher
# Runs preflight -> fast Debug build -> launches PromptForge.App
param(
    [switch]$NoLaunch
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

& "$PSScriptRoot\preflight.ps1"
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$appProject = Join-Path $repoRoot "src\PromptForge.App\PromptForge.App.csproj"
Write-Host "[Dev] Building PromptForge.App (Debug | x64)..." -ForegroundColor Cyan
& dotnet build $appProject --configuration Debug /p:Platform=x64
if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] Build failed." -ForegroundColor Red
    exit $LASTEXITCODE
}

$exePath = Join-Path $repoRoot "src\PromptForge.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\PromptForge.App.exe"
if (-not (Test-Path $exePath)) {
    Write-Host "[FAIL] Built executable not found at: $exePath" -ForegroundColor Red
    exit 1
}

if ($NoLaunch) {
    Write-Host "[OK]   Build succeeded (-NoLaunch specified): $exePath" -ForegroundColor Green
    exit 0
}

Write-Host "[Dev] Launching PromptForge Studio: $exePath" -ForegroundColor Green
Start-Process -FilePath $exePath -WorkingDirectory (Split-Path -Parent $exePath)
exit 0
