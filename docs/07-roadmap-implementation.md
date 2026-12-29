# 07 — Implementation Roadmap & Definition of Done

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Lộ trình:** Phase 1 -> Phase 4 (chia rõ 4 Batch cho Phase 4) kèm tiêu chí nghiệm thu đo lường được.

---

## Tổng quan Lộ trình Thực thi

```mermaid
flowchart LR
    P0["Phase 0: Docs, ADRs & .agents/ Governance (DONE)"] --> P1["Phase 1: Solution Scaffolding, SQLite WAL/FTS5, Vault & CI"]
    P1 --> P2["Phase 2: DAG Rule Engine, Compiler, Linter, Tokenizer & Upcaster"]
    P2 --> P3["Phase 3: Pack Sync/Rollback, Tech Radar, AI Ingestion & Pooled WebView2"]
    P3 --> P4A["Phase 4 — Batch A: Shell, Theme Tokens & Prompt Studio"]
    P4A --> P4B["Phase 4 — Batch B: Knowledge Hub & Block/Rule CMS"]
    P4B --> P4C["Phase 4 — Batch C: Projects Tracker, Export Bridge & Settings"]
    P4C --> P4D["Phase 4 — Batch D: QA, Memory/DPI Audit & Inno Setup Release"]
```

---

## Phase 1: Foundation, Storage, Security & Quality Gates
- **Mục tiêu:** Dựng khung 5-project `.NET 10 LTS` Clean/Hexagonal Solution, cấu hình bảo mật chuỗi cung ứng, SQLite WAL/FTS5 + Single-Writer Queue, DPAPI Secret Vault và cổng `verify`.
- **Hạng mục chính:**
  - Khởi tạo `PromptForgeStudio.slnx` (`Domain`, `Application`, `Infrastructure`, `App`, `Tests`), `Directory.Build.props` (`Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAudit`), `Directory.Packages.props`.
  - Triển khai `Result<T, AppError>`, `ErrorCodes`, `ISqliteWriteQueue` (`Channel<T>`), `0001_initial_schema.sql` (10 bảng + `prompt_blocks_fts` + triggers), `BackupRetentionManager` (max 5 bản), Idempotent Seed (Web Fullstack + Desktop Native).
  - Triển khai `WindowsDpapiSecretStore` (`ISecretStorePort`), `FileSystemGuard`, `LocalSettingsStore` (có `schemaVersion` + corrupt recovery), `NetArchTest` khóa biên giới `Domain`.
- **Definition of Done (DoD):**
  - `dotnet build` đạt 0 warning, 0 error; `dotnet list package --vulnerable --include-transitive` trả 0 lỗ hổng.
  - Unit & Integration tests cho SQLite Single-Writer Queue chịu tải 50 tác vụ ghi song song không sinh `SQLITE_BUSY`.
  - `NetArchTest` xác nhận `PromptForge.Domain` có 0 dependency ngoài.

---

## Phase 2: Deterministic Core Engine (80% Offline Brain)
- **Mục tiêu:** Hoàn thiện toàn bộ lõi biên dịch tất định, DAG Rule Engine, Cross-Phase Linter, Offline Tokenizer và Config Upcaster.
- **Hạng mục chính:**
  - `ConfigUpcasterPipeline` (`v1 -> vN`) và `LocalRepoScanner` (Read-only qua `FileSystemGuard`).
  - `JsonAstEvaluator` (`all`/`any`/`not`, `eq`, `neq`, `in`, `contains`, `exists`, `semver_lt`), `GraphValidator` (`RULE_CYCLE_DETECTED`), `RuleEngineService` (Topological Sort + Fail-fast `RULE_CONFLICT_AMBIGUOUS`), `DryRunSimulator`.
  - `PromptCompilerService` (2-Layer Base/Override, cấm `if/else` -> `TEMPLATE_LOGIC_FORBIDDEN`), `CrossPhaseContractLinter` (`LINT_UNRESOLVED_VAR`, `LINT_CROSS_PHASE_MISMATCH`), `TiktokenCounterService` (`Microsoft.ML.Tokenizers` `o200k_base`/`cl100k_base`).
- **Definition of Done (DoD):**
  - Benchmark biên dịch 5 Phases + Linter + Tokenize đạt `< 50ms` (P95) ở chế độ 100% offline.
  - 100% test coverage cho các ca lỗi `RULE_CYCLE_DETECTED`, `RULE_CONFLICT_AMBIGUOUS`, `TEMPLATE_LOGIC_FORBIDDEN`, `LINT_CROSS_PHASE_MISMATCH`, và độ chính xác token tiếng Việt có dấu.

---

## Phase 3: 3-Tier Knowledge Update System & Pooled `WebView2` Bridge
- **Mục tiêu:** Hoàn thiện đồng bộ Pack an toàn, Tech Radar nền, AI Ingestion 3 lớp phòng thủ và dịch vụ Pooled `WebView2` Sandboxed.
- **Hạng mục chính:**
  - **Tầng 1:** `KnowledgeSyncService` (SHA-256 Manifest + per-block hash, `manifestVersion`/`minAppVersion` check -> `SYNC_APP_VERSION_OUTDATED`, Zip Slip guard, tạo `knowledge_staging` cho xung đột User Override, `pack_history` 1-click Rollback).
  - **Tầng 2:** `TechRadarService` (background worker có `CancellationToken`, gọi `endoflife.date`/NuGet/npm/GitHub Advisory, cache fallback).
  - **Tầng 3:** `LlmProviderPort` adapters (OpenAI, Gemini, Claude BYOK qua DPAPI Vault + Local Ollama/LM Studio OpenAI-compatible) + 3-Layer Prompt Injection Defense (`< 2MB`, sanitizer, XML framing + JSON Schema, post-parse validators).
  - **Pooled `WebView2` Host:** Đóng gói offline bundle (CodeMirror 6 / diff + Prism) qua `https://appassets.local`, CSP nghiêm ngặt, tắt DevTools bản Release, đồng bộ Theme JSON `WebMessage`.
  - `DiagnosticBundleService` (log scrubbing + `.zip` export).
- **Definition of Done (DoD):**
  - Kiểm thử mô phỏng Prompt Injection bị chặn ở cả Lớp 1 và Lớp 3; 0 bản ghi nào ghi thẳng vào DB chính nếu chưa duyệt Staging.
  - Kiểm thử `DiagnosticBundleService` & `SecretScrubbingEnricher` xác nhận 0 rò rỉ API key, token hay username trong `.zip`.

---

## Phase 4: WinUI 3 Desktop UI, QA & Modern Inno Setup Release (4 Batches)

### Batch 4A — App Shell, Design Tokens, i18n & Prompt Studio
- Xây dựng `Themes/SemanticTokens.xaml` (Dark/Light/High-Contrast/Inactive), Custom TitleBar (`Ctrl+K`, Sync/Radar pill, Mica Alt), Single-Instance Mutex, Safe Multi-Monitor Window Restore, `.resw` (`vi-VN` & `en-US` + `i18n:check`).
- Triển khai **Màn hình 1 (Prompt Studio `35%/65%`)**, Data-Driven Wizard, Dynamic Phase Tabs, Linter & Token Budget Bar, `ThemeAdvisorDialog`, `CommandPalette` và Dirty State Guard.
- **DoD Batch 4A:** 0 mã màu HEX hardcode trong Page; 0 Emoji; biên dịch & hiển thị real-time không chặn UI Thread.

### Batch 4B — Knowledge Hub & Block/Rule CMS
- Triển khai **Màn hình 2 (Knowledge Hub `30%/70%`)** đủ 3 tab (Pack Sync & Rollback, Live Tech Radar, AI Ingestion & 3-Way Staging Diff Reviewer) + `ThreeWayMergeDialog`.
- Triển khai **Màn hình 3 (Block & Rule CMS)** với FTS5 search (`< 30ms`), danh sách Virtualized phân biệt Base vs Override, Block Editor, Logic Rules Inspector và **Dry-Run Rule Simulator**.
- **DoD Batch 4B:** Đủ 5 trạng thái UI trên cả 2 màn hình; cuộn 500+ blocks đạt 60fps; 1 Pooled `WebView2` duy nhất được tái sử dụng không leak handle.

### Batch 4C — Projects & Dynamic Phase Tracker, Export Bridge & Settings/Diagnostics
- Triển khai **Màn hình 4 (Projects & Dynamic Phase Tracker)** với Local Repo Scanner, Phase DoD Checklist, Snapshot History.
- Triển khai **Export Bridge** (`.zip` và ghi ra local repo kèm bắt buộc `ExportDiffConfirmDialog` + `audit_logs`).
- Triển khai **Màn hình 5 (Settings & Diagnostics)** với OS Secret Vault UI, Local Ollama config, Backup Retention Status, Log Viewer, Copy `correlationId` và Export Diagnostic Bundle (`.zip`).
- **DoD Batch 4C:** Ghi file ra repo local chỉ xảy ra sau khi duyệt `ExportDiffConfirmDialog`; toàn bộ phím tắt (`Ctrl+K`, `Ctrl+S`, `Ctrl+Shift+C`, `Ctrl+E`, `Ctrl+R`/`F5`, `Ctrl+,`, `Esc`) hoạt động chuẩn xác.

### Batch 4D — Hardening, Multi-DPI/Memory QA & Modern Inno Setup Release Packaging
- Kiểm thử toàn diện theo skill `desktop-qa-memory-audit`: đo Cold Start (`< 1.5s`), RAM (`< 250MB` sau 50 chu kỳ điều hướng), 0 double-scroll & 0 tràn ngang tại `1024x680` trên DPI `100% / 125% / 150% / 200%`, WCAG 2.1 AA contrast & keyboard-only navigation.
- Đóng gói Self-Contained `.NET 10` WinUI 3 Unpackaged với **Modern Inno Setup (`PrivilegesRequired=lowest`)** + `IAppUpdateService` (SHA-256 verified silent auto-update).
- **DoD Batch 4D:** Toàn bộ cổng `verify` xanh 100%, đạt toàn bộ KPI trong `docs/00-project-brief.md`, sẵn sàng phát hành.
