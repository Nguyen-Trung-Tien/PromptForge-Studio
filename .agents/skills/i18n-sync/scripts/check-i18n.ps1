# Verify 1-to-1 key parity between src/PromptForge.App/Strings/vi-VN/Resources.resw and en-US/Resources.resw
param(
    [string]$ViResw = "src/PromptForge.App/Strings/vi-VN/Resources.resw",
    [string]$EnResw = "src/PromptForge.App/Strings/en-US/Resources.resw"
)

if (-not (Test-Path $ViResw) -or -not (Test-Path $EnResw)) {
    Write-Error "Resource files not found: '$ViResw' or '$EnResw'."
    exit 1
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
