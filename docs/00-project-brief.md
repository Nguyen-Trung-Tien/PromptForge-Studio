# 00 — Project Brief & Architectural Critique: PromptForge Studio

> **Phiên bản tài liệu:** `V2.2` | **Trạng thái:** `PRODUCTION (v2.0 Architecture & UX Overhaul)` | **Chế độ Repo:** `ACTIVE`

---

## 1. Tầm nhìn & Mục tiêu sản phẩm

**PromptForge Studio** là ứng dụng Desktop bản địa (Native Windows) chuyên dụng để **biên dịch, kiểm lỗi hợp đồng (Contract Linting) và quản trị chuỗi Prompt Production** theo kiến trúc **Data-Driven Deterministic Prompt Compiler** (`80%` DAG Rule Engine tất định + `20%` Hexagonal LLM Port tùy chọn).

Ứng dụng giải quyết 3 điểm nghẽn cốt lõi khi xây dựng phần mềm quy mô lớn bằng AI Coding Agents:
1. **Prompt Drift & Mâu thuẫn chéo giữa các Phase:** Các prompt dài sinh thủ công thường bị lệch stack, quên error code hoặc sót biến `{{...}}` giữa Phase 0 (Docs) và Phase 4 (Implementation).
2. **Đóng cứng kiến trúc trong mã nguồn:** Khi có nền tảng mới (Mobile, Microservices) hoặc Phase 5+, công cụ thông thường phải sửa code và build lại `.exe`. PromptForge Studio tách toàn bộ cấu trúc Wizard, Phase, Atomic Blocks và Logic Rules ra **Knowledge Pack Manifest** để mở rộng nóng mà không cần phát hành lại bản dựng.
3. **Tri thức kỹ thuật lỗi thời nhưng cập nhật bừa bãi lại phá vỡ hệ thống:** Hệ thống cập nhật tri thức 3 tầng (Pack Sync có 3-Way Diff & Rollback, Live Tech Radar LTS/EOL/CVE, AI Knowledge Ingestion qua hàng chờ Staging duyệt tay) giúp tri thức luôn mới mà vẫn giữ nguyên tính chặt chẽ và bảo toàn 100% tùy chỉnh cá nhân.

---

## 2. User Persona & Vai trò (`SINGLE_OWNER`)

- **Persona chính:** Tech Lead / Principal Engineer / Solo Indie Architect sử dụng Windows 11, vận hành đa dự án (Greenfield & Brownfield) với các AI Agents (Antigravity, Claude Code, Cursor, GitHub Copilot).
- **Vai trò hệ thống (`Roles`):** `SINGLE_OWNER` — Toàn quyền quản trị dữ liệu cục bộ, cấu hình OS Secret Vault, đồng bộ/rollback Knowledge Pack, duyệt hàng chờ Staging và xuất prompt ra thư mục repo local.
- **Ngôn ngữ (`i18n`):** Song ngữ `vi` <-> `en` (Mặc định: `vi`), chuyển đổi nóng không hardcode chuỗi ở tầng Core.

---

## 3. Phạm vi sản phẩm: MVP (10 Module khép kín) vs Phase sau

### 3.1. Phạm vi MVP (Bắt buộc hoàn thiện ở Phase 1–4)
1. **Project Intake, Config Upcaster & Local Repo Scanner:** Nhập đặc tả dự án mới hoặc quét thư mục repo local (`BROWNFIELD_UPGRADE`) ở chế độ Read-only qua `FileSystemGuard` (`package.json`, `.csproj`, `Cargo.toml`, v.v.). Mọi `ProjectConfig` JSON gắn `schemaVersion` và đi qua **Config Upcaster Pipeline** (`v1 -> v2 -> vN`) khi mở dự án cũ.
2. **Data-Driven Smart Wizard & DAG Constraint Solver:** Render Wizard động từ Knowledge Pack Manifest (sẵn Web Fullstack + Desktop Native, mở rộng không cần sửa UI cho Mobile/Microservices). `RuleEngine` vận hành trên **DAG (Directed Acyclic Graph) + Topological Sort** kèm `GraphValidator` phát hiện chu trình (`RULE_CYCLE_DETECTED`) và **Fail-fast** khi xung đột cùng `priority` (`RULE_CONFLICT_AMBIGUOUS`).
3. **Theme Advisor Studio (Bước 0.5):** Gợi ý và xem trước trực quan 2 phương án Theme (`1 Backbone + 1 Accent`) kèm kiểm tra tương phản WCAG 2.1 AA trước khi khóa vào Phase 0.
4. **Strict Prompt Compiler & Dynamic Phase Studio:** Biên dịch real-time chuỗi Phase động (`Phase 0` -> `Phase 4`, sẵn sàng `Phase 5+`) từ Atomic Blocks kết hợp 2 tầng dữ liệu **Base Layer (Pack)** và **User Override Layer**. Cú pháp biến duy nhất `{{snake_case_var}}`, cấm tuyệt đối `if/else` hay vòng lặp trong `content_md`.
5. **Cross-Phase Contract Linter & Offline Token Budget:** Quét biến chưa thay thế (`{{...}}`, `[Điền...]`), đối chiếu chéo Contract Snapshot (stack, error codes, entities, auth mode) xuyên suốt các Phase và đếm token 100% offline bằng `Microsoft.ML.Tokenizers` (`o200k_base` / `cl100k_base`).
6. **Knowledge Pack Sync, Compatibility Guard, 3-Way Diff & Rollback (Tầng 1):** Đồng bộ Pack `.zip`/HTTPS theo SemVer + SHA-256 Manifest Hash + per-block `content_hash` + kiểm tra `manifestVersion`/`minAppVersion` (`SYNC_APP_VERSION_OUTDATED`), gộp xung đột qua **3-Way Diff** và **Rollback 1 chạm** từ `pack_history`.
7. **Live Tech Radar (Tầng 2):** Quét định kỳ ở chế độ nền (có `CancellationToken`) trạng thái LTS/EOL/CVE qua `endoflife.date`, NuGet, npm, GitHub Advisory và cảnh báo trực tiếp trên Wizard; đồng bộ động danh sách LLM Models mới.
8. **AI Knowledge Ingestion & Staging Diff Queue (Tầng 3):** Qua `ILlmProviderPort` (Cloud BYOK: OpenAI/Gemini/Claude + Local OpenAI-compatible: Ollama/LM Studio). Thả file `.md`/tài liệu (`< 2MB`, phòng thủ 3 lớp chống *Prompt Injection*) để trích xuất đề xuất vào `knowledge_staging` (`PENDING`) và duyệt tay qua Diff Viewer trước khi hợp nhất.
9. **Atomic Block, Logic Rule CMS & Dry-Run Simulator:** Tìm kiếm tức thì bằng SQLite FTS5, quản lý Base vs User Override, Version History và **Dry-Run Simulator** chạy thử tổ hợp cấu hình kèm vết kích hoạt/loại bỏ luật.
10. **Dynamic Phase Tracker, Export Bridge, OS Secret Vault & Diagnostic Bundle:** Theo dõi checklist DoD theo từng Phase, xuất `.zip` hoặc ghi trực tiếp `.agents/rules/` + `prompts/` ra repo local (bắt buộc Diff + `ConfirmDialog`), lưu API Key qua Windows DPAPI/Credential Manager và xuất **Diagnostic Bundle (`.zip`)** đã scrub 100% secret.

### 3.2. Ngoài phạm vi MVP (Post-MVP Roadmap)
- **Team Cloud Sync & RBAC đa thành viên:** Đồng bộ Pack & Project qua server nội bộ doanh nghiệp.
- **Plugin Marketplace & Custom WebAssembly Linter Rules:** Cho phép bên thứ 3 phát hành bộ luật mở rộng.
- **Ed25519 Cryptographic Pack Signing Authority:** Ký số xác thực nguồn gốc Pack chính thức (đã chừa sẵn trường `signature` trong Manifest Schema từ MVP).

---

## 4. Kiến trúc tổng thể (`DESKTOP_TOPOLOGY` & `DESKTOP_STACK`)

- **`REPO_MODE`:** `GREENFIELD`
- **`DESKTOP_TOPOLOGY`:** `LOCAL_EMBEDDED` (Core Services + SQLite WAL/FTS5 + Single-Writer Queue + Background Task Runner chạy nội bộ 100% offline-first; Internet chỉ dùng cho Pack Sync, Live Tech Radar và LLM BYOK/Local Ollama tùy chọn).
- **`INFRA_MODE`:** `NONE` (Không Docker, không Redis, không backend trung gian).
- **`PRIVILEGE_MODE`:** `STANDARD_USER` (Dữ liệu lưu tại `%LOCALAPPDATA%\PromptForgeStudio\`).
- **`DESKTOP_STACK`:**
  - Runtime: **C# `.NET 10 LTS`** (Latest Stable LTS — cấm .NET 8/9 đã EOL hoặc Preview/STS).
  - UI Shell: **WinUI 3 (Windows App SDK Stable mới nhất)** + **MVVM (`CommunityToolkit.Mvvm` Source Generators)**.
  - Storage: **SQLite WAL & FTS5** (`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3` mới nhất).
  - Tokenizer: **`Microsoft.ML.Tokenizers`** (`o200k_base` / `cl100k_base` offline 100%).
  - Diff & Markdown Highlight: Duy nhất **1 instance `WebView2` (Pooled & Sandboxed)** chạy Local Virtual Host `https://appassets.local` với bundle nhẹ (**CodeMirror 6 / diff engine + Prism/Highlight.js**).
  - Distribution: **Modern Inno Setup (`PrivilegesRequired=lowest`, Unpackaged Self-Contained `win-x64`)** kèm **Production Auto-Update Engine (`IAppUpdateService` + `IUpdateCleanupService`)** qua GitHub Releases (`latest.json` + Streaming SHA-256 + Silent `/AUTOUPDATE`, chi tiết trong [ADR-001](adr/ADR-001-desktop-topology-dotnet10-lts-and-supply-chain-security.md)).

### 4.1. Cấu trúc 5-Project Clean/Hexagonal Solution (`PromptForgeStudio.slnx`)

```mermaid
flowchart TD
    App["PromptForge.App (WinUI 3 Shell, Views, ViewModels, Pooled WebView2)"]
    Application["PromptForge.Application (Use Cases, DAG RuleEngine, Compiler, Linter, Ports)"]
    Infrastructure["PromptForge.Infrastructure (SQLite WAL/FTS5, DPAPI Vault, FileSystemGuard, HTTP, LLM, Tokenizers)"]
    Domain["PromptForge.Domain (Entities, Value Objects, Result/AppError, JSON AST, Zero External Deps)"]
    Tests["PromptForge.Tests (xUnit, Integration, NetArchTest Fitness)"]

    App --> Application
    App --> Infrastructure
    Infrastructure --> Application
    Infrastructure --> Domain
    Application --> Domain
    Tests --> App
    Tests --> Application
    Tests --> Infrastructure
    Tests --> Domain
```

> **Quy tắc biên dịch khóa cứng:** `PromptForge.Domain` có **0 dependency ngoài** (cấm tham chiếu WinUI, `CommunityToolkit.Mvvm`, `Microsoft.Data.Sqlite`, hay `System.Net.Http`). Ranh giới này được kiểm thử tự động bằng `NetArchTest` trong cổng `verify`.

---

## 5. Chỉ tiêu Kỹ thuật (KPIs)

| Hạng mục | Ngưỡng mục tiêu (SLO) | Phương pháp đo |
| :--- | :--- | :--- |
| **Cold Start Time** | `< 1.5s` (từ click icon đến First Interactive Frame) | Stopwatch từ `Program.Main` -> `MainWindow.Activated` |
| **Prompt Compile Time** | `< 50ms` (biên dịch đầy đủ 5+ Phases + Linter + Token Count) | BenchmarkDotNet / Diagnostics Timer (trung vị P95) |
| **RAM Footprint** | `< 250MB` (trạng thái làm việc chuẩn kèm 1 Pooled `WebView2`) | Working Set Private + WebView2 child process sum |
| **UI Frame Rate** | `60 fps` khi cuộn danh sách > 500 Atomic Blocks | WinUI 3 Virtualized `ItemsRepeater`/`ListView` |
| **UI Thread Blocking** | `0 ms` tác vụ I/O, SQLite, HTTP hoặc Tokenizer trên UI Thread | Async Audit + `ConfigureAwait(false)` trong Core |
| **Offline Capability** | `100%` Compile, Lint, Tokenize, CMS, Dry-Run, Export khi mất mạng | Kiểm thử khi ngắt kết nối mạng (Airplane Mode) |

---

## 6. Architectural Critique & Trade-offs (8 Rủi ro cốt tử & Phương án khóa cứng)

| # | Rủi ro cốt tử | Hệ quả nếu bỏ qua | Phương án khóa cứng trong PromptForge Studio |
| :--- | :--- | :--- | :--- |
| **1** | **Schema Drift** khi mở rộng Wizard/Platform mới | Dự án cũ crash khi deserialize JSON hoặc nạp Pack mới vào bản App cũ gây lỗi runtime. | Gắn `config_schema_version` cho mọi `ProjectConfig` + chạy qua **Config Upcaster Pipeline (`v1 -> v2 -> vN`)** bất biến; mọi Pack bắt buộc khai báo `manifestVersion` & `minAppVersion` (chặn nạp nếu `currentAppVersion < minAppVersion`, trả `SYNC_APP_VERSION_OUTDATED`). |
| **2** | **Rule Engine Cycles, Ambiguous Conflicts & Logic Leakage** | Vòng lặp vô hạn treo ứng dụng; 2 luật đối nghịch âm thầm ghi đè nhau theo thứ tự ngẫu nhiên; logic `if/else` chui vào Markdown khiến prompt không thể kiểm chứng. | Vận hành `RuleEngine` trên **DAG + Topological Sort** kèm `GraphValidator` báo `RULE_CYCLE_DETECTED`; xung đột cùng `priority` (`REQUIRE` vs `EXCLUDE`) **Fail-fast** báo `RULE_CONFLICT_AMBIGUOUS`; chỉ dùng JSON AST (`all`/`any`/`not`) và cấm tuyệt đối `if/else` trong `content_md` (`TEMPLATE_LOGIC_FORBIDDEN`). |
| **3** | **Ghi đè tùy chỉnh cá nhân** khi Sync Knowledge Pack | Người dùng mất toàn bộ tinh chỉnh prompt quý giá sau mỗi lần bấm Sync Pack mới. | Tách tuyệt đối 2 tầng: **Base Layer (`prompt_blocks`)** và **User Override Layer (`user_block_overrides` gắn `base_version` + `base_hash`)**. Khi Base thay đổi trên block đang bị override, đẩy vào **3-Way Diff** (Base cũ vs Pack mới vs User Override) và lưu snapshot vào `pack_history` để **Rollback 1 chạm**. |
| **4** | **LLM Vendor Lock-in & Prompt Injection** từ tài liệu ngoài | Phụ thuộc 1 hãng AI duy nhất; tài liệu `.md` độc hại chèn chỉ thị làm AI tự tạo luật phá hỏng hệ thống. | Cô lập hoàn toàn LLM sau `ILlmProviderPort` (Cloud BYOK OpenAI/Gemini/Claude + Local Ollama/LM Studio). Áp dụng **Phòng thủ 3 lớp**: (1) Pre-flight `< 2MB`, UTF-8 & lọc ký tự điều khiển/override; (2) XML untrusted delimiter + JSON Schema Structured Output; (3) Post-parse `GraphValidator` + `TemplateSyntaxValidator` trước khi đưa vào `knowledge_staging` (`PENDING`) bắt buộc duyệt tay. |
| **5** | **Sai lệch đếm Token tiếng Việt** | Công thức thô `chars / 4` lệch `30–60%` với tiếng Việt có dấu UTF-8, gây vượt context window khi chạy thực tế. | Sử dụng **`Microsoft.ML.Tokenizers`** (`o200k_base` / `cl100k_base`) chạy 100% offline trong `ITokenCounterService`, đảm bảo sai số ~0% so với tokenizer chuẩn của model đích. |
| **6** | **SQLite `SQLITE_BUSY`** khi Tech Radar + Sync + UI ghi đồng thời | Lỗi crash hoặc mất dữ liệu khi background worker và UI cùng mở write transaction. | Bật cứng `PRAGMA journal_mode=WAL`, `PRAGMA busy_timeout=5000`, `PRAGMA foreign_keys=ON` kết hợp **Single-Writer `Channel<T>` Queue** tuần tự hóa toàn bộ lệnh ghi vào 1 writer loop duy nhất; lệnh đọc chạy song song trên WAL snapshot. |
| **7** | **Memory/Handle Leak & UI Freeze** | Khởi tạo nhiều `WebView2` làm RAM phình > 500MB; quên hủy `CancellationToken` hoặc `EventHandler` gây rò rỉ bộ nhớ và treo app. | Tái sử dụng duy nhất **1 instance `WebView2` (Pooled & Sandboxed)** với bundle nhẹ (CodeMirror 6/diff + Prism) giữ RAM `< 250MB`; bắt buộc truyền `CancellationToken` cho mọi tác vụ nền; hủy đăng ký mọi `EventHandler` và `Dispose()` theo vòng đời View/Window. |
| **8** | **Path Traversal, Ghi đè nhầm repo local & Phình dung lượng backup** | Kẻ tấn công hoặc cấu hình sai ghi file ra ngoài repo (`../../Windows`); ghi đè mất code người dùng; ổ đĩa đầy vì file `.db` backup tích tụ vô hạn. | Mọi thao tác đọc/ghi đĩa bắt buộc qua `FileSystemGuard` (`Path.GetFullPath()` + root-boundary check); Export ra repo local bắt buộc hiện `ExportDiffConfirmDialog` trước khi ghi đè; `BackupRetentionManager` tự động sao lưu trước migration/sync lớn và giữ tối đa **5 bản gần nhất**. |
