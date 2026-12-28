# Verify PromptForge.Domain has zero forbidden references
param([string]$DomainPath = "src/PromptForge.Domain")

if (-not (Test-Path $DomainPath)) {
    Write-Host "Domain path '$DomainPath' not created yet (Phase 0). Skipping."
    exit 0
}

$forbidden = @("Microsoft.UI.Xaml", "CommunityToolkit.Mvvm", "Microsoft.Data.Sqlite", "System.Net.Http")
$violations = Select-String -Path "$DomainPath\**\*.cs" -Pattern ($forbidden -join "|") -ErrorAction SilentlyContinue
if ($violations) {
    Write-Error "Forbidden namespace detected in PromptForge.Domain:"
    $violations | ForEach-Object { Write-Host "$($_.Path):$($_.LineNumber): $($_.Line)" }
    exit 1
}
Write-Host "OK: PromptForge.Domain is clean."
