# AGENTS.md — PromptForge Studio AI Governance Entrypoint

> **Đọc bắt buộc trước mọi thao tác:** Mọi AI Agent làm việc trên kho mã nguồn **PromptForge Studio** phải tuân thủ 100% bộ quy tắc tại `.agents/rules/` và tài liệu kiến trúc tại `docs/`.

## 1. Quy tắc bắt buộc (`.agents/rules/`)
1. [00-architecture.md](.agents/rules/00-architecture.md) — Kiến trúc 5-Project Clean/Hexagonal, MVVM, cấm Domain import WinUI/SQLite, cấm logic trong `content_md`.
2. [01-code-standards-threading.md](.agents/rules/01-code-standards-threading.md) — `.NET 10 LTS`, `Nullable=enable`, `TreatWarningsAsErrors=true`, cấm `.Result`/`.Wait()`, SQLite Single-Writer Queue, Pooled `WebView2` & `IDisposable`.
3. [02-desktop-ui-anti-slop.md](.agents/rules/02-desktop-ui-anti-slop.md) — Semantic ResourceDictionary Tokens (cấm hardcode HEX), Mica Alt, Anti-double-scroll, Multi-DPI, Virtualization, 5 UI states, 0 Emoji.
4. [03-security-permissions.md](.agents/rules/03-security-permissions.md) — Windows DPAPI Vault, `FileSystemGuard`, SHA-256 & `minAppVersion`, WebView2 Sandbox, AI 3-Layer Anti-Injection, Log Scrubbing, `NuGetAudit`, và **4-Tier File Permission Matrix**.
5. [04-git-quality-gates.md](.agents/rules/04-git-quality-gates.md) — Conventional Commits và cổng `verify` (build + `NuGetAudit` + `i18n:check` + test).

## 2. Skills chuyên biệt (`.agents/skills/`)
- `core-service-module` — Xây dựng Core Service, Port, DAG Rule Engine, Compiler, Linter theo chuẩn `Result<T, AppError>`.
- `desktop-ui-feature` — Xây dựng Page/Dialog WinUI 3 tuân thủ Semantic Tokens, 5 trạng thái UI, Virtualization và phím tắt.
- `db-migration-safe` — Tạo migration append-only (`Tier 2`), FTS5 triggers và kiểm tra `BackupRetentionManager`.
- `i18n-sync` — Đồng bộ 1-1 khóa `.resw` (`vi-VN` <-> `en-US`) và `ErrorCodes`.
- `desktop-qa-memory-audit` — Kiểm thử hiệu năng, RAM `< 250MB`, Multi-DPI `100%–200%`, WCAG AA và Handle/WebView2 Leak.

## 3. Nguồn sự thật kiến trúc (`docs/`)
- `docs/00-project-brief.md` -> `docs/07-roadmap-implementation.md` và `docs/adr/ADR-001` -> `ADR-005`.
