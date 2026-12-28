# Sample QA & Memory Audit Report
- **Build:** `v1.0.0-rc1` (`.NET 10 LTS`, Release, WinUI 3 Unpackaged)
- **Cold Start:** `1.12s` (PASS `< 1.5s`)
- **Compile 5 Phases + Linter + Tokenizer:** `28ms` P95 (PASS `< 50ms`)
- **RAM after 50 Navigation + Diff Dialog Cycles:** `186MB` (PASS `< 250MB`, `1` Pooled `WebView2`)
- **Diagnostic Bundle Scrubbing:** `0 leaks` (PASS)
- **NuGetAudit (`--vulnerable --include-transitive`):** `0 vulnerabilities` (PASS)
