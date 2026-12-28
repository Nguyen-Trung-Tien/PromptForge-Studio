# PromptForge Studio - Preflight Environment Check
# Compatible with Windows PowerShell 5.1 and PowerShell 7+ (pwsh)
$ErrorActionPreference = "Stop"

Write-Host "[Preflight] Checking PromptForge Studio development prerequisites..." -ForegroundColor Cyan
$failed = $false

# 1. Check .NET 10 SDK
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnetCmd) {
    Write-Host "[FAIL] .NET SDK not found in PATH." -ForegroundColor Red
    Write-Host "       Fix: winget install Microsoft.DotNet.SDK.10" -ForegroundColor Yellow
    $failed = $true
} else {
    $sdks = & dotnet --list-sdks 2>$null
    $hasNet10 = $sdks | Where-Object { $_ -match '^10\.' }
    if (-not $hasNet10) {
        Write-Host "[FAIL] .NET 10 LTS SDK is not installed." -ForegroundColor Red
        Write-Host "       Fix: winget install Microsoft.DotNet.SDK.10" -ForegroundColor Yellow
        $failed = $true
    } else {
        Write-Host "[OK]   .NET 10 SDK detected: $($hasNet10[-1])" -ForegroundColor Green
    }
}

# 2. Check Windows App SDK Runtime
try {
    $winAppRuntime = Get-AppxPackage -Name "*WindowsAppRuntime*" -ErrorAction SilentlyContinue
    if (-not $winAppRuntime) {
        Write-Host "[FAIL] Windows App SDK Runtime package was not found." -ForegroundColor Red
        Write-Host "       Fix: winget install Microsoft.WindowsAppRuntime.1.8" -ForegroundColor Yellow
        $failed = $true
    } else {
        $latestRuntime = $winAppRuntime | Sort-Object Version -Descending | Select-Object -First 1
        Write-Host "[OK]   Windows App Runtime detected: $($latestRuntime.Name) ($($latestRuntime.Version))" -ForegroundColor Green
    }
} catch {
    Write-Host "[FAIL] Could not query Windows App Runtime packages: $($_.Exception.Message)" -ForegroundColor Red
    $failed = $true
}

# 3. Check write permission to %LOCALAPPDATA%\PromptForgeStudio\
$appDataRoot = Join-Path $env:LOCALAPPDATA "PromptForgeStudio"
try {
    if (-not (Test-Path $appDataRoot)) {
        New-Item -ItemType Directory -Path $appDataRoot -Force | Out-Null
    }
    $probeFile = Join-Path $appDataRoot (".preflight_" + [Guid]::NewGuid().ToString("N") + ".tmp")
    [System.IO.File]::WriteAllText($probeFile, "ok")
    Remove-Item -Path $probeFile -Force
    Write-Host "[OK]   Write permission verified: $appDataRoot" -ForegroundColor Green
} catch {
    Write-Host "[FAIL] Cannot write to $appDataRoot : $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "       Fix: Ensure current user has Modify permissions on $appDataRoot" -ForegroundColor Yellow
    $failed = $true
}

if ($failed) {
    Write-Host "[Preflight] FAILED. Resolve the issues above and re-run." -ForegroundColor Red
    exit 1
}

Write-Host "[Preflight] All checks passed." -ForegroundColor Green
exit 0
