# PromptForge Studio - 9-Step Production Release Pipeline (PS 5.1 & PS 7 compatible)
# Fail-Fast at every step. Produces:
#   - artifacts/release/PromptForgeStudio-Setup-v<ver>.exe
#   - artifacts/release/latest.json (UTF-8 no-BOM, LF)
#   - artifacts/release/SHA256SUMS.txt
#   - artifacts/release/bom.cdx.json (CycloneDX SBOM)
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$ChangelogVi = "",
    [string]$ChangelogEn = "",
    [string]$DownloadBaseUrl = "https://github.com/Nguyen-Trung-Tien/PromptForge-Studio/releases/download",
    [switch]$SkipPrompt
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot "Directory.Build.props"
$appProj = Join-Path $repoRoot "src\PromptForge.App\PromptForge.App.csproj"
$issPath = Join-Path $repoRoot "installer\PromptForge.iss"
$publishDir = Join-Path $repoRoot "artifacts\publish\win-x64"
$releaseDir = Join-Path $repoRoot "artifacts\release"

function Write-Step([string]$Title) {
    Write-Host "`n============================================================" -ForegroundColor Cyan
    Write-Host " $Title" -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor Cyan
}

function Write-Utf8NoBomLf([string]$Path, [string]$Text) {
    $lf = $Text.Replace("`r`n", "`n").Replace("`r", "`n")
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $lf, $enc)
}

# ------------------------------------------------------------------
# STEP 1: Preflight (.NET 10 SDK, SemVer, ISCC.exe discovery)
# ------------------------------------------------------------------
Write-Step "[1/9] Preflight Check (.NET 10 SDK, SemVer, Inno Setup ISCC.exe)"

if ($Version -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9\.]+)?$') {
    throw "Invalid SemVer format: '$Version'. Expected Major.Minor.Patch (e.g. 1.0.1)."
}

$dotnetVer = (& dotnet --version 2>&1 | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or -not $dotnetVer.StartsWith("10.")) {
    throw ".NET 10 SDK is required. Found: '$dotnetVer'."
}
Write-Host "[OK]   .NET SDK: $dotnetVer" -ForegroundColor Green

$isccCandidates = @(
    $env:INNO_SETUP_PATH,
    (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
)
$isccExe = $null
foreach ($cand in $isccCandidates) {
    if (-not [string]::IsNullOrWhiteSpace($cand) -and (Test-Path $cand)) {
        $isccExe = $cand
        break
    }
}
if (-not $isccExe) {
    throw "Inno Setup compiler (ISCC.exe) not found. Install Inno Setup 6/7 or set INNO_SETUP_PATH."
}
Write-Host "[OK]   ISCC.exe: $isccExe" -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 2: Brand Assets Check
# ------------------------------------------------------------------
Write-Step "[2/9] Brand Assets Verification"
$requiredBrandFiles = @(
    "assets\branding\app.ico",
    "assets\branding\logo-256.png",
    "installer\assets\wizard-banner-100.bmp",
    "installer\assets\wizard-banner-150.bmp",
    "installer\assets\wizard-banner-200.bmp",
    "installer\assets\wizard-small-100.bmp",
    "installer\assets\wizard-small-150.bmp",
    "installer\assets\wizard-small-200.bmp"
)
$missingBrand = $false
foreach ($rel in $requiredBrandFiles) {
    if (-not (Test-Path (Join-Path $repoRoot $rel))) {
        $missingBrand = $true
        break
    }
}
if ($missingBrand) {
    Write-Host "[INFO] Missing brand assets -> running generate-brand-assets.ps1..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "generate-brand-assets.ps1")
    if ($LASTEXITCODE -ne 0) { throw "generate-brand-assets.ps1 failed." }
}
Write-Host "[OK]   All brand & installer visual assets present." -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 3: Sync Version in Directory.Build.props (SSoT, UTF-8 no BOM)
# ------------------------------------------------------------------
Write-Step "[3/9] Syncing Version '$Version' in Directory.Build.props"
$coreVer = ($Version -split '-')[0]
$fourPartVer = "$coreVer.0"
$propsText = Get-Content -Path $propsPath -Raw -Encoding UTF8
$propsText = [regex]::Replace($propsText, '<Version>[^<]*</Version>', "<Version>$Version</Version>")
$propsText = [regex]::Replace($propsText, '<AssemblyVersion>[^<]*</AssemblyVersion>', "<AssemblyVersion>$fourPartVer</AssemblyVersion>")
$propsText = [regex]::Replace($propsText, '<FileVersion>[^<]*</FileVersion>', "<FileVersion>$fourPartVer</FileVersion>")
$propsText = [regex]::Replace($propsText, '<InformationalVersion>[^<]*</InformationalVersion>', "<InformationalVersion>$Version</InformationalVersion>")
Write-Utf8NoBomLf -Path $propsPath -Text $propsText
Write-Host "[OK]   Directory.Build.props synced to v$Version ($fourPartVer)." -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 4: Clean previous build & publish artifacts
# ------------------------------------------------------------------
Write-Step "[4/9] Cleaning Previous Artifacts & Release Build"
if (Test-Path (Join-Path $repoRoot "artifacts\publish")) {
    Remove-Item -Recurse -Force (Join-Path $repoRoot "artifacts\publish")
}
if (Test-Path $releaseDir) {
    Remove-Item -Recurse -Force $releaseDir
}
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null

& dotnet clean (Join-Path $repoRoot "build\PromptForgeStudio.slnx") --configuration Release /p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "dotnet clean failed." }
Write-Host "[OK]   Clean completed." -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 5: Quality Gate (verify.ps1)
# ------------------------------------------------------------------
Write-Step "[5/9] Running Master Quality Gate (verify.ps1)"
& (Join-Path $PSScriptRoot "verify.ps1")
if ($LASTEXITCODE -ne 0) { throw "verify.ps1 quality gate failed! Aborting release." }
Write-Host "[OK]   Quality Gate 5/5 passed." -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 6: Publish Self-Contained win-x64 (Unpackaged + ReadyToRun)
# ------------------------------------------------------------------
Write-Step "[6/9] Publishing Self-Contained WinUI 3 Unpackaged (win-x64)"
& dotnet publish $appProj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Platform=x64 `
    -p:PublishReadyToRun=true `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -p:Deterministic=true `
    -p:TreatWarningsAsErrors=true `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

foreach ($req in @("PromptForge.App.exe", "app.ico", "Assets\WebView\index.html", "Strings\vi-VN\Resources.resw", "Strings\en-US\Resources.resw")) {
    if (-not (Test-Path (Join-Path $publishDir $req))) {
        throw "Missing required asset in publish output: $req"
    }
}
Write-Host "[OK]   Publish verified at $publishDir" -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 7: Compile Modern Inno Setup Installer
# ------------------------------------------------------------------
Write-Step "[7/9] Compiling Modern Inno Setup Installer"
& $isccExe "/DMyAppVersion=$Version" "/DSourceDir=$publishDir" "/DOutputDir=$releaseDir" $issPath
if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed to compile installer." }

$setupFileName = "PromptForgeStudio-Setup-v$Version.exe"
$setupPath = Join-Path $releaseDir $setupFileName
if (-not (Test-Path $setupPath)) {
    throw "Expected installer not found at $setupPath."
}
Write-Host "[OK]   Installer compiled: $setupPath" -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 8: Hash, Manifest (latest.json UTF-8 no-BOM LF), SHA256SUMS & SBOM
# ------------------------------------------------------------------
Write-Step "[8/9] Generating SHA-256, latest.json, SHA256SUMS.txt & CycloneDX SBOM"
$fileInfo = Get-Item $setupPath
$sha256 = (Get-FileHash -Path $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sizeBytes = [int64]$fileInfo.Length
$releaseDateUtc = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
$downloadUrl = "$($DownloadBaseUrl.TrimEnd('/'))/v$Version/$setupFileName"

$viList = if ([string]::IsNullOrWhiteSpace($ChangelogVi)) {
    @("Cập nhật PromptForge Studio phiên bản v$Version")
} else {
    @($ChangelogVi)
}
$enList = if ([string]::IsNullOrWhiteSpace($ChangelogEn)) {
    @("PromptForge Studio release v$Version")
} else {
    @($ChangelogEn)
}

function ConvertTo-JsonStringLiteral([string]$Value) {
    $escaped = $Value.Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
    return "`"$escaped`""
}

function ConvertTo-JsonStringArray([string[]]$Items) {
    $parts = @($Items | ForEach-Object { ConvertTo-JsonStringLiteral $_ })
    return "[" + ($parts -join ", ") + "]"
}

# Build latest.json explicitly so PS 5.1 never unwraps 1-element arrays or escapes UTF-8 Vietnamese
$latestJson = @"
{
  "schemaVersion": 1,
  "version": $(ConvertTo-JsonStringLiteral $Version),
  "releaseDateUtc": $(ConvertTo-JsonStringLiteral $releaseDateUtc),
  "minOsBuild": 19041,
  "downloadUrl": $(ConvertTo-JsonStringLiteral $downloadUrl),
  "fileName": $(ConvertTo-JsonStringLiteral $setupFileName),
  "fileSizeBytes": $sizeBytes,
  "sha256": $(ConvertTo-JsonStringLiteral $sha256),
  "mandatory": false,
  "changelog": {
    "vi": $(ConvertTo-JsonStringArray $viList),
    "en": $(ConvertTo-JsonStringArray $enList)
  }
}
"@
$latestJsonPath = Join-Path $releaseDir "latest.json"
Write-Utf8NoBomLf -Path $latestJsonPath -Text ($latestJson + "`n")

$sumsPath = Join-Path $releaseDir "SHA256SUMS.txt"
Write-Utf8NoBomLf -Path $sumsPath -Text "$sha256  $setupFileName`n"

# CycloneDX 1.5 SBOM from Directory.Packages.props
[xml]$pkgXml = Get-Content (Join-Path $repoRoot "Directory.Packages.props") -Raw -Encoding UTF8
$components = @()
foreach ($pv in $pkgXml.Project.ItemGroup.PackageVersion) {
    if ($pv.Include -and $pv.Version) {
        $components += [ordered]@{
            type    = "library"
            name    = $pv.Include
            version = $pv.Version
            purl    = "pkg:nuget/$($pv.Include)@$($pv.Version)"
        }
    }
}
$sbomObj = [ordered]@{
    bomFormat   = "CycloneDX"
    specVersion = "1.5"
    version     = 1
    metadata    = [ordered]@{
        timestamp = $releaseDateUtc
        component = [ordered]@{
            type    = "application"
            name    = "PromptForge Studio"
            version = $Version
        }
    }
    components  = $components
}
$sbomPath = Join-Path $releaseDir "bom.cdx.json"
Write-Utf8NoBomLf -Path $sbomPath -Text (($sbomObj | ConvertTo-Json -Depth 6) + "`n")
Write-Host "[OK]   Generated latest.json, SHA256SUMS.txt, and bom.cdx.json ($($components.Count) packages)." -ForegroundColor Green

# ------------------------------------------------------------------
# STEP 9: Self-Verification Gate
# ------------------------------------------------------------------
Write-Step "[9/9] Self-Verification Gate (Re-reading latest.json vs Disk)"
$parsed = Get-Content -Path $latestJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
$recomputedHash = (Get-FileHash -Path $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$recomputedSize = (Get-Item $setupPath).Length

if ($parsed.sha256 -ne $recomputedHash) {
    throw "Self-verification FAILED: latest.json sha256 ($($parsed.sha256)) != disk ($recomputedHash)."
}
if ([int64]$parsed.fileSizeBytes -ne [int64]$recomputedSize) {
    throw "Self-verification FAILED: latest.json fileSizeBytes ($($parsed.fileSizeBytes)) != disk ($recomputedSize)."
}

# Verify UTF-8 without BOM and strict JSON array format for changelog.vi / changelog.en
$rawBytes = [System.IO.File]::ReadAllBytes($latestJsonPath)
if ($rawBytes.Length -ge 3 -and $rawBytes[0] -eq 0xEF -and $rawBytes[1] -eq 0xBB -and $rawBytes[2] -eq 0xBF) {
    throw "Self-verification FAILED: latest.json contains UTF-8 BOM!"
}
$rawLatestText = Get-Content -Path $latestJsonPath -Raw -Encoding UTF8
if ($rawLatestText -notmatch '"vi"\s*:\s*\[' -or $rawLatestText -notmatch '"en"\s*:\s*\[') {
    throw "Self-verification FAILED: latest.json changelog.vi/en must be JSON arrays!"
}

$sizeMb = [Math]::Round($recomputedSize / 1MB, 2)
Write-Host "`n================ RELEASE SUMMARY (v$Version) ================" -ForegroundColor Green
Write-Host " Version      : v$Version"
Write-Host " Installer    : $setupPath"
Write-Host " Size         : $sizeMb MB ($recomputedSize bytes)"
Write-Host " SHA-256      : $recomputedHash"
Write-Host " Manifest     : $latestJsonPath (UTF-8 no-BOM, LF verified)"
Write-Host " Checksums    : $sumsPath"
Write-Host " SBOM         : $sbomPath"
Write-Host "=============================================================" -ForegroundColor Green

if (-not $SkipPrompt) {
    $open = Read-Host "Mo thu muc artifacts\release? (Y/N)"
    if ($open -match '^[Yy]') {
        Start-Process explorer.exe -ArgumentList "`"$releaseDir`""
    }
}
exit 0
