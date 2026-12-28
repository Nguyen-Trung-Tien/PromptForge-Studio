# PromptForge Studio - Final Release QA Soak Test (Read-Only Install Dir + 30 Navigation Cycles)
param(
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "artifacts\release\$Version\win-x64"
$readOnlyDir = Join-Path $env:TEMP "PromptForgeStudio_ReadOnlyQA_$([Guid]::NewGuid().ToString('N').Substring(0,8))"
$reportPath = Join-Path $env:TEMP "promptforge_qa_soak_report.json"

if (-not (Test-Path (Join-Path $publishDir "PromptForge.App.exe"))) {
    Write-Host "[FAIL] Publish directory not found. Run scripts/package.ps1 first." -ForegroundColor Red
    exit 1
}

Write-Host "[QA] Copying publish output to Read-Only test directory: $readOnlyDir" -ForegroundColor Cyan
Copy-Item -Path $publishDir -Destination $readOnlyDir -Recurse -Force

# Mark all files in the simulated install directory as Read-Only
Get-ChildItem -Path $readOnlyDir -Recurse -File | ForEach-Object { $_.IsReadOnly = $true }

if (Test-Path $reportPath) { Remove-Item -Force $reportPath }

$exe = Join-Path $readOnlyDir "PromptForge.App.exe"
Write-Host "[QA] Launching Release binary in --qa-soak mode (30 navigation cycles across 5 screens)..." -ForegroundColor Cyan
$proc = Start-Process -FilePath $exe -ArgumentList "--qa-soak", "--qa-report", "`"$reportPath`"" -PassThru
$exited = $proc.WaitForExit(60000)

if (-not $exited) {
    $proc.Kill()
    Write-Host "[FAIL] Soak test timed out after 60s." -ForegroundColor Red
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
Write-Host "`n================ QA SOAK TEST REPORT ================" -ForegroundColor Green
Write-Host " Cold Start           : $($json.coldStartMs) ms (SLO < 1500 ms)"
Write-Host " Navigation Cycles    : $($json.cycles)"
Write-Host " Peak Working Set RAM : $($json.peakRamMb) MB (SLO < 250 MB)"
Write-Host " Steady RAM (Post-GC) : $($json.steadyRamMb) MB (SLO < 250 MB)"
Write-Host " WebView2 Instances   : $($json.webView2InstanceCount) (SLO <= 1)"
Write-Host "=====================================================" -ForegroundColor Green

if ($json.webView2InstanceCount -gt 1) {
    Write-Host "[FAIL] Pooled WebView2 leaked multiple instances!" -ForegroundColor Red
    exit 1
}
if ($json.steadyRamMb -gt 250) {
    Write-Host "[WARN] Steady RAM exceeded 250 MB target." -ForegroundColor Yellow
}
exit 0
