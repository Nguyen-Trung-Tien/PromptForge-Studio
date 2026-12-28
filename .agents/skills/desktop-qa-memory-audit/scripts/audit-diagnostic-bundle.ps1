# Scan an exported Diagnostic Bundle (.zip) for leaked secrets or raw user profile paths
param([Parameter(Mandatory=$true)][string]$ZipPath)

if (-not (Test-Path $ZipPath)) {
    Write-Error "Diagnostic bundle not found: $ZipPath"
    exit 1
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("pf_audit_" + [Guid]::NewGuid().ToString("N"))
Expand-Archive -Path $ZipPath -DestinationPath $tempDir -Force

$patterns = @(
    'sk-[A-Za-z0-9_-]{20,}',
    'AIza[0-9A-Za-z_-]{30,}',
    'ghp_[A-Za-z0-9]{30,}',
    'github_pat_[A-Za-z0-9_]{20,}',
    'Bearer\s+[A-Za-z0-9._-]{20,}',
    'C:\\Users\\[^\\]+\\'
)

$leaks = Get-ChildItem -Path $tempDir -Recurse -File | Select-String -Pattern ($patterns -join "|")
Remove-Item -Path $tempDir -Recurse -Force

if ($leaks) {
    Write-Error "SECURITY FAIL: Potential secret or user path leak detected in Diagnostic Bundle!"
    $leaks | ForEach-Object { Write-Host "$($_.Filename):$($_.LineNumber)" }
    exit 1
}
Write-Host "OK: Diagnostic Bundle passed zero-secret-leak audit."
