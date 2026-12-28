# Desktop QA & Memory Audit SLO Matrix
| Metric | Threshold | Verification Method |
| :--- | :--- | :--- |
| Cold Start | `< 1.5s` | Release build stopwatch to First Interactive Frame |
| Prompt Compile (5 Phases + Lint + Tokenize) | `< 50ms` (P95) | Offline benchmark |
| Working Set RAM (incl. 1 Pooled WebView2) | `< 250MB` | Task Manager / Process WorkingSet64 after 50 nav cycles |
| FTS5 Search (1000+ blocks) | `< 30ms` | Integration benchmark |
| DPI Scaling (`100%–200%`) | 0 overflow / 0 double-scroll | Visual inspection at `1024x680` |
| Diagnostic Bundle Scrub | 0 leaked secrets/usernames | `scripts/audit-diagnostic-bundle.ps1` |
