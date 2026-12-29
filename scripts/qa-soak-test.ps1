# PromptForge Studio - Final Release QA Soak Test (Read-Only Install Dir + 50 Navigation Cycles)
param(
    [string]$Version = "1.0.1"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "artifacts\release\$Version\win-x64"
if (-not (Test-Path (Join-Path $publishDir "PromptForge.App.exe"))) {
    $fallbackPublish = Join-Path $repoRoot "artifacts\publish\win-x64"
    if (Test-Path (Join-Path $fallbackPublish "PromptForge.App.exe")) {
        $publishDir = $fallbackPublish
    }
}
$readOnlyDir = Join-Path $env:TEMP "PromptForgeStudio_ReadOnlyQA_$([Guid]::NewGuid().ToString('N').Substring(0,8))"
$reportPath = Join-Path $env:TEMP "promptforge_qa_soak_report.json"

if (-not (Test-Path (Join-Path $publishDir "PromptForge.App.exe"))) {
    Write-Host "[FAIL] Publish directory not found at $publishDir. Run scripts/package.ps1 -Version $Version first." -ForegroundColor Red
    exit 1
}

Write-Host "[QA] Copying publish output to Read-Only test directory: $readOnlyDir" -ForegroundColor Cyan
Copy-Item -Path $publishDir -Destination $readOnlyDir -Recurse -Force

# Mark all files in the simulated install directory as Read-Only
Get-ChildItem -Path $readOnlyDir -Recurse -File | ForEach-Object { $_.IsReadOnly = $true }

if (Test-Path $reportPath) { Remove-Item -Force $reportPath }

$exe = Join-Path $readOnlyDir "PromptForge.App.exe"
Write-Host "[QA] Launching Release binary in --qa-soak mode (50 navigation cycles across 5 screens)..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $exe -ArgumentList "--qa-soak", "--qa-report", "`"$reportPath`"" -PassThru
$exited = $proc.WaitForExit(90000)

if (-not $exited) {
    $proc.Kill()
    Write-Host "[FAIL] Soak test timed out after 90s." -ForegroundColor Red
    exit 1
}

# Cleanup read-only test directory
Get-ChildItem -Path $readOnlyDir -Recurse -File | ForEach-Object { $_.IsReadOnly = $false }
Remove-Item -Path $readOnlyDir -Recurse -Force -ErrorAction SilentlyContinue

if (-not (Test-Path $reportPath)) {
    Write-Host "[FAIL] Soak report was not produced at $reportPath." -ForegroundColor Red
    exit 1
}

$json = Get-Content -Path $reportPath -Raw | ConvertFrom-Json
Write-Host "`n================ QA SOAK TEST REPORT (v$($json.appVersion)) ================" -ForegroundColor Green
Write-Host " Cold Start           : $($json.coldStartMs) ms (SLO < 1500 ms)"
Write-Host " Navigation Cycles    : $($json.cycles)"
Write-Host " Baseline RAM (Warmup): $($json.baselineRamMb) MB"
Write-Host " Peak Working Set RAM : $($json.peakRamMb) MB (SLO < 250 MB)"
Write-Host " Steady RAM (Post-GC) : $($json.steadyRamMb) MB (SLO < 250 MB)"
Write-Host " RAM Drift            : $($json.ramDriftMb) MB (SLO < 15 MB)"
Write-Host " HandleCount          : $($json.initialHandleCount) -> $($json.finalHandleCount) (delta: $($json.handleDelta))"
Write-Host " WebView2 Instances   : $($json.webView2InstanceCount) (SLO <= 1)"
Write-Host "==================================================================" -ForegroundColor Green

$failed = $false
if ($json.webView2InstanceCount -gt 1) {
    Write-Host "[FAIL] Pooled WebView2 leaked multiple instances ($($json.webView2InstanceCount))!" -ForegroundColor Red
    $failed = $true
}
if ($json.coldStartMs -ge 1500) {
    Write-Host "[FAIL] Cold Start exceeded 1500 ms SLO ($($json.coldStartMs) ms)!" -ForegroundColor Red
    $failed = $true
}
if ($json.steadyRamMb -ge 250) {
    Write-Host "[FAIL] Steady RAM exceeded 250 MB SLO ($($json.steadyRamMb) MB)!" -ForegroundColor Red
    $failed = $true
}
if ($json.ramDriftMb -ge 15) {
    Write-Host "[FAIL] RAM Drift exceeded 15 MB SLO ($($json.ramDriftMb) MB)!" -ForegroundColor Red
    $failed = $true
}
if ($failed) { exit 1 }
exit 0
