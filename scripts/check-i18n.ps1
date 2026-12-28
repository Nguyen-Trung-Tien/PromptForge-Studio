# PromptForge Studio - i18n Resource Parity Checker
# Verifies 100% key parity between Strings/vi-VN/Resources.resw and Strings/en-US/Resources.resw
# and validates all required ErrorCodes keys.
param(
    [string]$ViResw = "",
    [string]$EnResw = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($ViResw)) {
    $ViResw = Join-Path $repoRoot "src\PromptForge.App\Strings\vi-VN\Resources.resw"
}
if ([string]::IsNullOrWhiteSpace($EnResw)) {
    $EnResw = Join-Path $repoRoot "src\PromptForge.App\Strings\en-US\Resources.resw"
}

Write-Host "[i18n] Checking parity between vi-VN and en-US Resources.resw..." -ForegroundColor Cyan

if (-not (Test-Path $ViResw)) {
    Write-Host "[FAIL] Missing Vietnamese resource file: $ViResw" -ForegroundColor Red
    exit 1
}
if (-not (Test-Path $EnResw)) {
    Write-Host "[FAIL] Missing English resource file: $EnResw" -ForegroundColor Red
    exit 1
}

[xml]$viXml = Get-Content -Path $ViResw -Encoding UTF8 -Raw
[xml]$enXml = Get-Content -Path $EnResw -Encoding UTF8 -Raw

$viData = @($viXml.root.data)
$enData = @($enXml.root.data)

$errors = New-Object System.Collections.Generic.List[string]

# Check duplicate keys
$viDupes = $viData | Group-Object -Property name | Where-Object { $_.Count -gt 1 }
foreach ($d in $viDupes) { $errors.Add("Duplicate key in vi-VN: $($d.Name)") }

$enDupes = $enData | Group-Object -Property name | Where-Object { $_.Count -gt 1 }
foreach ($d in $enDupes) { $errors.Add("Duplicate key in en-US: $($d.Name)") }

# Check empty values
foreach ($item in $viData) {
    if ([string]::IsNullOrWhiteSpace($item.value)) {
        $errors.Add("Empty value in vi-VN for key: $($item.name)")
    }
}
foreach ($item in $enData) {
    if ([string]::IsNullOrWhiteSpace($item.value)) {
        $errors.Add("Empty value in en-US for key: $($item.name)")
    }
}

$viKeys = @($viData | ForEach-Object { $_.name } | Sort-Object -Unique)
$enKeys = @($enData | ForEach-Object { $_.name } | Sort-Object -Unique)

$missingInEn = @($viKeys | Where-Object { $_ -notin $enKeys })
$missingInVi = @($enKeys | Where-Object { $_ -notin $viKeys })

foreach ($k in $missingInEn) { $errors.Add("Key present in vi-VN but missing in en-US: $k") }
foreach ($k in $missingInVi) { $errors.Add("Key present in en-US but missing in vi-VN: $k") }

# Verify required ErrorCodes keys
$requiredErrorKeysFile = Join-Path $repoRoot ".agents\skills\i18n-sync\resources\required-error-keys.txt"
if (Test-Path $requiredErrorKeysFile) {
    $requiredKeys = @(Get-Content -Path $requiredErrorKeysFile -Encoding UTF8 | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() })
    foreach ($req in $requiredKeys) {
        if ($req -notin $viKeys) { $errors.Add("Required ErrorCode key missing in vi-VN: $req") }
        if ($req -notin $enKeys) { $errors.Add("Required ErrorCode key missing in en-US: $req") }
    }
}

if ($errors.Count -gt 0) {
    Write-Host "[FAIL] i18n parity check failed with $($errors.Count) error(s):" -ForegroundColor Red
    foreach ($err in $errors) {
        Write-Host "  - $err" -ForegroundColor Red
    }
    exit 1
}

Write-Host "[OK]   i18n parity verified: $($viKeys.Count) keys matched 100% (vi-VN <-> en-US <-> ErrorCodes)." -ForegroundColor Green
exit 0
