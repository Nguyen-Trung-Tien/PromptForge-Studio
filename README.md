<div align="center">

<img src="./assets/branding/logo-256.png" alt="PromptForge Studio Logo" width="88" height="88" />

# PromptForge Studio

**IDE Biên dịch Prompt Kỹ thuật Ngoại tuyến cho Windows — `.NET 10 LTS` · `WinUI 3 Unpackaged` · `Deterministic DAG`**

[![Version](https://img.shields.io/badge/version-1.0.1-3B82F6?style=for-the-badge)](./CHANGELOG.md)
[![Runtime](https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=for-the-badge&logo=dotnet)](./Directory.Build.props)
[![UI](https://img.shields.io/badge/WinUI%203-Unpackaged%20x64-0078D4?style=for-the-badge&logo=windows)](./src/PromptForge.App/PromptForge.App.csproj)
[![Storage](https://img.shields.io/badge/SQLite-WAL%20%2B%20FTS5-003B57?style=for-the-badge&logo=sqlite)](./src/PromptForge.Infrastructure/Database/Migrations/0001_initial_schema.sql)
[![Tests](https://img.shields.io/badge/Tests-75%2F75%20Passed-3FB950?style=for-the-badge)](#kiểm-định--chỉ-số-thực-đo-v101)
[![Security](https://img.shields.io/badge/NuGetAudit-0%20CVE-1A7F37?style=for-the-badge)](#bảo-mật--phòng-thủ-đa-tầng)

*Biên dịch, kiểm lỗi hợp đồng chéo Phase và quản trị hệ thống Prompt kỹ thuật bằng **DAG Rule Engine xác định**, **2-Layer Override** và **3-Tier Knowledge Update** — chạy 100% cục bộ, tốc độ mili-giây, không khóa công nghệ.*

[Kiến trúc 3D](#kiến-trúc-3d-phân-tầng-5-project-hexagonal) · [5 Màn hình](#5-màn-hình-cốt-lõi) · [Chỉ số thực đo](#kiểm-định--chỉ-số-thực-đo-v101) · [Bảo mật](#bảo-mật--phòng-thủ-đa-tầng) · [Cài đặt & Phát triển](#yêu-cầu-hệ-thống--lệnh-phát-triển) · [Tài liệu](#tài-liệu-kiến-trúc--adrs)

</div>

---

## Kiến trúc 3D Phân tầng (5-Project Hexagonal)

**PromptForge Studio** được tổ chức theo không gian phân tầng **3 chiều** (Tầng hiển thị → Tầng ứng dụng & Luật → Lõi miền thuần → Tầng hạ tầng & OS Sandbox), khóa cứng ranh giới biên dịch bằng `NetArchTest`:

```text
      ╔══════════════════════════════════════════════════════════════════════════╗
      ║  LAYER 4 · PRESENTATION SHELL (PromptForge.App — WinUI 3 Unpackaged)    ║
      ║  Mica Alt TitleBar · 5 Pages · 7 Themed Dialogs · PooledWebViewHost     ║
      ║  SemanticTokens (Dark / Light / HighContrast) · Live i18n (vi-VN/en-US) ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  MVVM + IBackgroundTaskRunner
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 3 · APPLICATION & ORCHESTRATION (PromptForge.Application)        ║
      ║  PromptCompiler · CrossPhaseContractLinter · KnowledgeSyncService       ║
      ║  AiKnowledgeIngestion (3-Layer Defense) · ConfigUpcaster · Ports        ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  Pure Result<T, AppError>
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 2 · PURE DOMAIN CORE (PromptForge.Domain — 0 External Deps)      ║
      ║  DeterministicRuleEngine · GraphValidator (Kahn DAG) · JsonAstEvaluator ║
      ║  ThreeWayDiffEngine · FtsQuerySanitizer · ErrorCodes (32 codes)         ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  Hexagonal Port Adapters
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 1 · INFRASTRUCTURE & OS SANDBOX (PromptForge.Infrastructure)     ║
      ║  SQLite WAL+FTS5 (Single-Writer Queue) · Windows DPAPI Secret Vault     ║
      ║  FileSystemGuard · Tiktoken (Offline) · BYOK/Ollama · Diagnostic Scrub  ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 0 · LOCAL STORAGE (%LOCALAPPDATA%\PromptForgeStudio\)            ║
      ║  data/promptforge.db · backups/ (<=5) · vault/ · logs/ · webview2/      ║
      ╚══════════════════════════════════════════════════════════════════════════╝
```

```mermaid
flowchart TB
    subgraph L4["Layer 4: PromptForge.App (WinUI 3 Shell)"]
        MW["MainWindow (Mica Alt + Shortcuts + Dual Dirty Guard)"]
        P1["Prompt Studio"]
        P2["Knowledge Hub"]
        P3["Block & Rule CMS"]
        P4["Projects & DoD"]
        P5["Settings & Diagnostics"]
        WV["Single PooledWebViewHost (https://appassets.local)"]
    end

    subgraph L3["Layer 3: PromptForge.Application (Use Cases & Ports)"]
        CMP["PromptCompilerService + CrossPhaseContractLinter"]
        SYN["KnowledgeSyncService (3-Tier + 1-Click Rollback)"]
        AI["AiKnowledgeIngestionService (3-Layer Anti-Injection)"]
        UPC["ConfigUpcasterPipeline"]
    end

    subgraph L2["Layer 2: PromptForge.Domain (0 External Dependencies)"]
        DAG["DeterministicRuleEngine + GraphValidator (DAG)"]
        DIFF["ThreeWayDiffEngine (LF/CRLF Normalized)"]
        FTS["FtsQuerySanitizer + Result&lt;T, AppError&gt;"]
    end

    subgraph L1["Layer 1: PromptForge.Infrastructure (Adapters)"]
        DB["SQLite WAL + FTS5 + Single-Writer Queue"]
        VAULT["Windows DPAPI Secret Vault"]
        FSG["FileSystemGuard + ExportBridge + RepoScanner"]
        TOK["TiktokenCounterService (o200k_base / cl100k_base)"]
        TASK["BackgroundTaskRunner (Live ActiveTasks)"]
    end

    MW --> P1 & P2 & P3 & P4 & P5
    P1 & P2 --> WV
    P1 & P3 & P4 --> CMP
    P2 --> SYN & AI
    P4 --> UPC
    CMP & SYN & AI --> DAG & DIFF & FTS
    CMP --> TOK
    SYN & AI & CMP --> DB
    AI --> VAULT
    P4 --> FSG
    P2 & MW --> TASK
```

---

## 5 Màn hình Cốt lõi

| Màn hình | Bố cục | Năng lực chính |
| :--- | :--- | :--- |
| **1. Prompt Studio** | Split-Pane `35% / 65%` | Smart Wizard sinh động từ `manifest.json`, DAG Rule Engine real-time, Tech Radar badges, `ThemeAdvisorDialog` (Bước 0.5 chuẩn WCAG 2.1 AA), Debounced Live Compile (`180ms` + Monotonic Sequence Guard), `PooledWebViewHost` Markdown + Raw, Offline Tokenizer (`o200k_base`/`cl100k_base`), Cross-Phase Contract Linter. |
| **2. Knowledge Hub** | `30% / 70%` · 3 Tabs | **Tab 1:** Đồng bộ Pack (HTTPS/`.zip`, kiểm chứng SHA-256 + `minAppVersion` + 1-Click Rollback). **Tab 2:** Live Tech Radar (TTL `24h`, ETag `304`, Force Refresh). **Tab 3:** AI Ingestion (`< 2MB`, 3 lớp chống Prompt Injection, BYOK OpenAI/Gemini hoặc Local Ollama) + `ThreeWayMergeDialog` dùng chung `PooledWebViewHost`. |
| **3. Block & Rule CMS** | Split-Pane `35% / 65%` | Tìm kiếm toàn văn SQLite FTS5 (`FtsQuerySanitizer` an toàn với `.NET`, `C#`, `"quote"`, `-`, dấu tiếng Việt), chỉnh sửa tầng `user_block_overrides` tách biệt `prompt_blocks` gốc, quản trị `logic_rules` chặn chu trình DAG và **Dry-Run Rule Simulator**. |
| **4. Projects & DoD Tracker** | Split-Pane `38% / 62%` | `VirtualizedListPane`, Local Repo Scanner (`BROWNFIELD_UPGRADE`, Read-Only qua `FileSystemGuard`), `IConfigUpcaster`, checklist Definition of Done (`phase_checklist_json`), khôi phục Snapshot trực tiếp về Studio và **Export Bridge** (`.zip` & ghi Repo Local qua `ExportDiffConfirmDialog` với LCS Diff + hoàn tác theo lô khi gặp `IO_FILE_LOCKED`). |
| **5. Settings & Diagnostics** | Single-Scroll `0 Double Scroll` | Thẻ About + **Auto-Update Engine** (SemVer, Streaming SHA-256, Retry, Silent Inno Setup + Auto-Cleanup), Windows DPAPI Secret Vault (0 plaintext), Local Ollama/LM Studio, đổi nóng Theme & Ngôn ngữ (`vi-VN` $\leftrightarrow$ `en-US`), `BackupRetentionManager` (tối đa 5 bản `.db`), Serilog Log Viewer và **Export Diagnostic Bundle (`.zip`)**. |

### Trải nghiệm Desktop Native
- **Custom TitleBar Mica Alt** kèm `Passthrough` drag region chuẩn DPI, `ActiveProjectBadge`, `SyncStatusButton` nối trực tiếp `IBackgroundTaskRunner` và `CommandPalette` (`Ctrl+K`).
- **Dual Dirty State Guard** chặn cả chuyển tab Sidebar, chuyển block/tab con trong CMS lẫn bấm `X` đóng cửa sổ Windows khi có thay đổi chưa lưu.
- **Bộ phím tắt không xung đột:** `Ctrl+K` (Command Palette), `Ctrl+S` (Lưu Snapshot / Override), `Ctrl+Shift+C` (Copy Phase), `Ctrl+E` (Export Bridge), `Ctrl+N` (Tạo dự án), `Ctrl+,` (Cài đặt), `F5` / `Ctrl+R` (Làm mới), `Delete` (Xóa mục chọn — tự khóa khi đang mở Dialog hoặc focus ô nhập liệu).

---

## Kiểm định & Chỉ số Thực đo (`v1.0.1`)

Toàn bộ chỉ số dưới đây được đo trực tiếp trên bản **Release `win-x64`** chạy trong thư mục cài đặt **Read-Only** qua `scripts/verify.ps1` và `scripts/qa-soak-test.ps1`:

| Hạng mục kiểm định | Mục tiêu SLO | Kết quả thực đo (`v1.0.1`) | Trạng thái |
| :--- | :--- | :--- | :---: |
| **Release Build (`TreatWarningsAsErrors=true`)** | `0 warning, 0 error` | `0 Warning(s), 0 Error(s)` | PASS |
| **Supply Chain (`NuGetAudit --include-transitive`)** | `0 CVE` | `0 vulnerable packages` (6/6 projects) | PASS |
| **i18n Parity (`vi-VN` $\leftrightarrow$ `en-US`)** | `100%` | `237 / 237 keys` (gồm 38 `ErrorCodes`) | PASS |
| **XAML Semantic Token Gate** | `0 HEX, 0 Emoji, 0 Hardcoded` | `0 violations` (7/7 XAML files) | PASS |
| **Automated Tests (Unit + Integration + NetArchTest)** | `100%` | **`75 / 75 PASSED`** (33 Domain + 42 Infra) | PASS |
| **Cold Start (Read-Only Install Dir)** | `< 1500 ms` | **`707.2 ms`** | PASS |
| **Compile 5 Phases + Linter + Tokenize** | `< 50 ms` | **`< 50 ms`** | PASS |
| **Offline Vietnamese Tokenizer (`Tiktoken`)** | `< 30 ms` | **`2 ms`** | PASS |
| **RAM Soak Test (50 chu kỳ chuyển 5 trang)** | `< 250 MB` | Peak **`230.0 MB`** · Steady **`13.9 MB`** | PASS |
| **RAM Drift (50 chu kỳ sau warmup)** | `< 15 MB` | **`7.2 MB`** | PASS |
| **HandleCount Trend (50 chu kỳ)** | Ổn định | `1220 -> 1250` (`+30`, không rò rỉ tuyến tính) | PASS |
| **Pooled `WebView2` Instances** | `<= 1` | **`1`** | PASS |
| **SQLite `EXPLAIN QUERY PLAN` (`>= 1.000` blocks)** | `0 FULL TABLE SCAN` | **`0 SCAN`** (100% Index & FTS5 Virtual Table) | PASS |

---

## Bảo mật & Phòng thủ Đa tầng

- **Windows DPAPI Secret Vault (`WindowsDpapiSecretStore`):** Mã hóa mọi API Key / Token bằng `DataProtectionScope.CurrentUser` + entropy, ghi atomic `.tmp → replace`; tuyệt đối không lưu plaintext vào JSON/SQLite/log.
- **`FileSystemGuard`:** Chuẩn hóa `Path.GetFullPath()`, khóa ranh giới thư mục gốc, chặn UNC (`\\`), chặn traversal (`..\`), chặn fake-prefix (`repo` vs `repo-evil`), chặn symlink/junction escape (`IO_SYMLINK_BLOCKED`).
- **`WebView2` Sandbox:** Phục vụ duy nhất qua virtual host nội bộ `https://appassets.local`, CSP `connect-src 'none'; object-src 'none'`, tắt DevTools ở bản Release, chặn điều hướng ra ngoài và thoát HTML chống XSS.
- **AI Ingestion 3-Layer Defense:** Giới hạn `< 2MB`, lọc ký tự điều khiển & heuristic Prompt Injection (`AI_INJECTION_BLOCKED`), bọc `<untrusted_document nonce="...">`, chạy hậu kiểm `TemplateValidator` + `GraphValidator` và **100% chỉ đưa vào `knowledge_staging` (`PENDING`)** chờ người dùng duyệt tay.
- **Diagnostic Log Scrubbing:** Xóa sạch Bearer Token, `sk-*`, `ghp_*`, `github_pat_*`, `AIza*`, và tên người dùng Windows thật trước khi nén `.zip`.

---

## Cấu trúc Kho mã nguồn

```text
PromptForge Studio/
├── src/
│   ├── PromptForge.Domain/          # Lõi thuần (0 dependency): DAG, AST, 3-Way Diff, FTS Sanitizer, ErrorCodes
│   ├── PromptForge.Application/     # Use Cases, Compiler, Cross-Phase Linter, Sync, AI Ingestion, Hexagonal Ports
│   ├── PromptForge.Infrastructure/  # SQLite WAL/FTS5, Single-Writer Queue, DPAPI Vault, FileSystemGuard, Tiktoken, LLM Adapters
│   └── PromptForge.App/             # WinUI 3 Unpackaged Shell, 5 Pages, Dialogs, SemanticTokens, PooledWebViewHost, .resw i18n
├── tests/
│   ├── PromptForge.Domain.Tests/    # 33 tests: DAG, Linter, Diff, Upcaster, NetArchTest Architecture Fitness
│   └── PromptForge.Infrastructure.Tests/ # 33 tests: SQLite WAL/FTS5, Query Plan, Concurrency, DPAPI, Sync, Security
├── scripts/                         # preflight.ps1, dev.ps1, verify.ps1, package.ps1, qa-soak-test.ps1, check-i18n.ps1, check-xaml-tokens.ps1
├── docs/                            # Đặc tả 00→07 & ADR-001→ADR-005
├── Directory.Build.props            # .NET 10, Nullable=enable, TreatWarningsAsErrors=true, NuGetAudit
├── Directory.Packages.props         # Central Package Management (0 CVE)
├── PromptForgeStudio.slnx           # Solution 6 projects
└── CHANGELOG.md                     # Lịch sử phiên bản (v1.0.0 → v1.0.1)
```

---

## Yêu cầu Hệ thống & Lệnh Phát triển

- **Hệ điều hành:** Windows 10 (`19041+`) / Windows 11 (`x64`)
- **Công cụ:** `.NET 10 SDK` + Windows App SDK `1.8`

```powershell
# 1. Build toàn bộ Solution và chạy trực tiếp ứng dụng (không cần thêm cờ Platform)
dotnet build
dotnet run --project src/PromptForge.App

# (Hoặc đứng trong thư mục app: cd src\PromptForge.App; dotnet build; dotnet run)

# 2. Kiểm tra môi trường / chạy launcher Dev
.\scripts\preflight.ps1
.\scripts\dev.ps1

# 3. Chạy toàn bộ 5 cổng chất lượng (Release Build 0 warning + NuGetAudit + i18n + XAML Tokens + 75 Tests)
.\scripts\verify.ps1

# 4. Phát hành 1 chạm chuẩn Production (Build + Verify + Publish win-x64 + Modern Inno Setup + latest.json + SHA256SUMS + SBOM)
.\release.bat 1.0.1 --skip-prompt

# 5. Đóng gói Portable ZIP (phụ trợ) & Chạy Soak Test 50 chu kỳ trên thư mục Read-Only
.\scripts\package.ps1 -Version 1.0.1
.\scripts\qa-soak-test.ps1 -Version 1.0.1
```

### Tách biệt Dữ liệu Tĩnh & Động (An toàn trong thư mục cài đặt Read-Only)
- **Tài nguyên tĩnh (Read-Only):** Đọc từ `AppContext.BaseDirectory` (`Assets/WebView/`, `Strings/{lang}/Resources.resw`).
- **Dữ liệu động (Read-Write):** 100% ghi tại `%LOCALAPPDATA%\PromptForgeStudio\` (`data/promptforge.db`, `backups/`, `vault/`, `logs/`, `config.json`, `webview2/`).

---

## Cấu trúc Knowledge Pack (`manifest.json`)

```json
{
  "manifestVersion": "1.0.0",
  "packId": "pack_core_v1",
  "packVersion": "1.0.1",
  "minAppVersion": "1.0.0",
  "platforms": ["WEB_FULLSTACK", "DESKTOP_NATIVE"],
  "phases": ["phase_0", "phase_1", "phase_2", "phase_3", "phase_4"],
  "wizardSteps": [
    {
      "id": "core_identity",
      "labelKey": "Wizard_Step_Identity",
      "fields": [
        { "key": "projectName", "labelKey": "Wizard_Field_ProjectName", "fieldType": "text" }
      ]
    }
  ]
}
```

---

## Tài liệu Kiến trúc & ADRs

- [CHANGELOG.md](./CHANGELOG.md) — Chi tiết các mốc phát hành (`v1.0.0`, `v1.0.1`).
- [docs/00-project-brief.md](./docs/00-project-brief.md) · [docs/01-prd-functional-specs.md](./docs/01-prd-functional-specs.md) — Tầm nhìn & Đặc tả chức năng.
- [docs/02-security-privilege-rbac.md](./docs/02-security-privilege-rbac.md) · [docs/03-database-storage-schema.md](./docs/03-database-storage-schema.md) — Bảo mật & Lược đồ SQLite WAL/FTS5.
- [docs/04-ipc-api-contract-errors.md](./docs/04-ipc-api-contract-errors.md) · [docs/05-design-system-ui-spec.md](./docs/05-design-system-ui-spec.md) · [docs/06-page-by-page-blueprint.md](./docs/06-page-by-page-blueprint.md) — Hợp đồng lỗi, Design System & Blueprint 5 màn hình.
- [docs/07-roadmap-implementation.md](./docs/07-roadmap-implementation.md) & `docs/adr/ADR-001` → `ADR-005` — Lộ trình và các Quyết định Kiến trúc.
