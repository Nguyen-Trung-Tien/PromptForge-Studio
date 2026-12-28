# Detect hardcoded HEX colors in WinUI 3 Pages/Controls (excluding Themes/SemanticTokens.xaml)
param([string]$AppPath = "src/PromptForge.App")

if (-not (Test-Path $AppPath)) {
    Write-Host "App path '$AppPath' not created yet (Phase 0). Skipping."
    exit 0
}

$files = Get-ChildItem -Path $AppPath -Recurse -Filter "*.xaml" | Where-Object { $_.FullName -notmatch "Themes\\SemanticTokens\.xaml$" }
$violations = $files | Select-String -Pattern '#[0-9A-Fa-f]{6,8}'
if ($violations) {
    Write-Error "Hardcoded HEX color found in XAML Page/UserControl:"
    $violations | ForEach-Object { Write-Host "$($_.Path):$($_.LineNumber): $($_.Line)" }
    exit 1
}
Write-Host "OK: Zero hardcoded HEX colors outside SemanticTokens.xaml."
