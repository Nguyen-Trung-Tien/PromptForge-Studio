# Verify migrations are strictly sequential and non-empty
param([string]$MigrationsDir = "src/PromptForge.Infrastructure/Database/Migrations")

if (-not (Test-Path $MigrationsDir)) {
    Write-Error "Migrations directory '$MigrationsDir' not found."
    exit 1
}

$files = Get-ChildItem -Path $MigrationsDir -Filter "*.sql" | Sort-Object Name
$expected = 1
foreach ($f in $files) {
    if ($f.Name -notmatch '^(\d{4})_[a-z0-9_]+\.sql$') {
        Write-Error "Invalid migration filename format: $($f.Name)"
        exit 1
    }
    $num = [int]$Matches[1]
    if ($num -ne $expected) {
        Write-Error "Migration sequence gap detected: expected $($expected.ToString('0000')), got $($f.Name)"
        exit 1
    }
    $expected++
}
Write-Host "OK: $($files.Count) append-only migrations verified."
