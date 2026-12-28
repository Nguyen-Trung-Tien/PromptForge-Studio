# PromptForge Studio - Master Quality Gate (verify)
# Runs: 1) Release Build -> 2) NuGet Audit -> 3) i18n Parity -> 4) XAML Tokens -> 5) Tests
$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot "build\PromptForgeStudio.slnx"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host " PromptForge Studio - Quality Gate (verify.ps1)" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# Step 1: Release Build with TreatWarningsAsErrors=true
Write-Host "`n[1/5] Building Solution (Release | x64 | TreatWarningsAsErrors=true)..." -ForegroundColor Cyan
& dotnet build $solution --configuration Release /p:Platform=x64 /p:TreatWarningsAsErrors=true
if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] Step 1 (Release Build) failed." -ForegroundColor Red
    exit 1
}
Write-Host "[OK]   Step 1 passed (0 warnings, 0 errors)." -ForegroundColor Green

# Step 2: NuGet Vulnerability Scan (Direct + Transitive)
Write-Host "`n[2/5] Scanning NuGet packages for known vulnerabilities (--include-transitive)..." -ForegroundColor Cyan
$vulnOutput = & dotnet list $solution package --vulnerable --include-transitive 2>&1
$vulnExit = $LASTEXITCODE
$vulnText = ($vulnOutput | Out-String)
Write-Host $vulnText
if ($vulnExit -ne 0) {
    Write-Host "[FAIL] Step 2 (dotnet list package --vulnerable) returned exit code $vulnExit." -ForegroundColor Red
    exit 1
}
if ($vulnText -match 'has the following vulnerable packages' -or $vulnText -match '(?m)^\s+>\s+\S+\s+\S+\s+(Low|Moderate|High|Critical)\b') {
    Write-Host "[FAIL] Step 2 detected vulnerable NuGet packages!" -ForegroundColor Red
    exit 1
}
Write-Host "[OK]   Step 2 passed (0 vulnerable packages)." -ForegroundColor Green

# Step 3: i18n Parity Check
Write-Host "`n[3/5] Checking i18n .resw parity..." -ForegroundColor Cyan
& "$PSScriptRoot\check-i18n.ps1"
if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] Step 3 (check-i18n.ps1) failed." -ForegroundColor Red
    exit 1
}

# Step 4: XAML Tokens, Emoji & Hardcoded UI Text Check
Write-Host "`n[4/5] Checking XAML Semantic Tokens & 0 Emoji / 0 Hardcoded Text..." -ForegroundColor Cyan
& "$PSScriptRoot\check-xaml-tokens.ps1"
if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] Step 4 (check-xaml-tokens.ps1) failed." -ForegroundColor Red
    exit 1
}

# Step 5: Unit, Integration & Architecture Fitness Tests
Write-Host "`n[5/5] Running all automated tests (Release | --no-build)..." -ForegroundColor Cyan
& dotnet test $solution --no-build --configuration Release /p:Platform=x64 --verbosity normal
if ($LASTEXITCODE -ne 0) {
    Write-Host "[FAIL] Step 5 (dotnet test) failed." -ForegroundColor Red
    exit 1
}

Write-Host "`n============================================================" -ForegroundColor Green
Write-Host " ALL QUALITY GATES PASSED (5/5)" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
exit 0
