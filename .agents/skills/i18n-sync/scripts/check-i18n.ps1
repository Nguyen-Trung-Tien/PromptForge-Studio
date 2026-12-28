# Verify 1-to-1 key parity between Strings/vi-VN/Resources.resw and Strings/en-US/Resources.resw
param(
    [string]$ViResw = "Strings/vi-VN/Resources.resw",
    [string]$EnResw = "Strings/en-US/Resources.resw"
)

if (-not (Test-Path $ViResw) -or -not (Test-Path $EnResw)) {
    Write-Host "Resource files not created yet (Phase 0). Skipping i18n check."
    exit 0
}

[xml]$viXml = Get-Content $ViResw -Encoding UTF8
[xml]$enXml = Get-Content $EnResw -Encoding UTF8

$viKeys = $viXml.root.data | ForEach-Object { $_.name } | Sort-Object -Unique
$enKeys = $enXml.root.data | ForEach-Object { $_.name } | Sort-Object -Unique

$missingInEn = $viKeys | Where-Object { $_ -notin $enKeys }
$missingInVi = $enKeys | Where-Object { $_ -notin $viKeys }

if ($missingInEn -or $missingInVi) {
    if ($missingInEn) { Write-Error "Keys missing in en-US: $($missingInEn -join ', ')" }
    if ($missingInVi) { Write-Error "Keys missing in vi-VN: $($missingInVi -join ', ')" }
    exit 1
}
Write-Host "OK: i18n parity verified ($($viKeys.Count) keys)."
