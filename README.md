<div align="center">

<img src="./assets/branding/readme-hero-3d.jpg" alt="PromptForge Studio 3D Isometric Hero" width="100%" />

<br />

<img src="./assets/branding/logo-256.png" alt="PromptForge Studio Logo" width="84" height="84" />

# PromptForge Studio

**IDE Quản trị Prompts · Skills · Rules · Quy trình giao Task Agent cho Windows**  
*`.NET 10 LTS` · `WinUI 3 Unpackaged (x64)` · `SQLite WAL + FTS5` · `Antigravity Workspace Sync`*

[![CI Quality Gate](https://img.shields.io/github/actions/workflow/status/Nguyen-Trung-Tien/PromptForge-Studio/ci.yml?branch=main&style=for-the-badge&label=CI%20Quality%20Gate)](./.github/workflows/ci.yml)
[![Runtime](https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=for-the-badge&logo=dotnet)](./Directory.Build.props)
[![UI](https://img.shields.io/badge/WinUI%203-Fluent%202%20Mica%20Alt-0078D4?style=for-the-badge&logo=windows)](./src/PromptForge.App/PromptForge.App.csproj)
[![Storage](https://img.shields.io/badge/SQLite-WAL%20%2B%20FTS5-003B57?style=for-the-badge&logo=sqlite)](./src/PromptForge.Infrastructure/Database/Migrations/)
[![Tests](https://img.shields.io/badge/Tests-88%2F88%20Passed-3FB950?style=for-the-badge)](#kiểm-định-chất-lượng--chỉ-số-thực-đo)
[![Security](https://img.shields.io/badge/NuGetAudit-0%20CVE-1A7F37?style=for-the-badge)](#bảo-mật--phòng-thủ-đa-tầng)
[![i18n](https://img.shields.io/badge/i18n-vi--VN%20%E2%86%94%20en--US%20(463%20keys)-0969DA?style=for-the-badge)](./src/PromptForge.App/Strings/)

*Quản lý tập trung **Kho Prompt dùng chung** (phân loại **Web / Mobile / Desktop / App Native**), **Gói Skills thư mục đầy đủ (`SKILL.md` + `scripts/` + `references/`)**, **Agent Rules (`.agents/rules/*.md` & `AGENTS.md`)**, **Quy trình Prompt giao Task cho Agent** và **Đồng bộ 2 cấp Global/Project có xem Diff** — chạy 100% cục bộ, ngoại tuyến, tốc độ mili-giây.*

[Tính năng nổi bật](#6-màn-hình-cốt-lõi) · [Kiến trúc 3D Phân tầng](#kiến-trúc-3d-phân-tầng-clean--hexagonal) · [Kiểm định & Chỉ số](#kiểm-định-chất-lượng--chỉ-số-thực-đo) · [Bảo mật](#bảo-mật--phòng-thủ-đa-tầng) · [Cài đặt & CI/CD](#yêu-cầu-hệ-thống--lệnh-phát-triển)

</div>

---

## 6 Màn hình Cốt lõi

| # | Màn hình | Bố cục Responsive | Năng lực chính |
| :---: | :--- | :--- | :--- |
| **1** | **Prompts & Kho dùng chung** | `28* / 72*` · Adaptive | Thư viện Prompt tái sử dụng có tìm kiếm toàn văn **SQLite FTS5** (hỗ trợ dấu tiếng Việt), phân loại theo nền tảng dự án (**Tất cả / Web / Mobile / Desktop / App Native**), lọc **Kho dùng chung**, ghim yêu thích, thanh điền nhanh biến `{{var}}`, **Xem trước tô màu cú pháp**, đếm token ngoại tuyến (`o200k_base`), sao chép 1 chạm (`Ctrl+Shift+C`), **nhập hàng loạt nhiều tệp `.md`**, lịch sử phiên bản & khôi phục 1 chạm, **Xuất/Nhập gói Kho dùng chung (`.json`)**. |
| **2** | **Skills (3-Pane Studio)** | `24* / 23* / 53*` · Adaptive | Quản lý trọn gói thư mục Skill theo chuẩn Antigravity (`SKILL.md` kèm YAML frontmatter + `scripts/`, `references/`, `resources/`). Tạo/sửa/xóa tệp con trực tiếp, bật **Xem trước có màu cú pháp** (tô màu YAML frontmatter, Markdown & mã nguồn), **Nhập / Xuất nguyên thư mục Skill**. |
| **3** | **Rules (Antigravity)** | `28* / 72*` · Adaptive | Quản trị `.agents/rules/*.md` và tệp gốc `AGENTS.md` theo phạm vi (`Global` / `Project`) và thứ tự ưu tiên `Priority`. Hỗ trợ nhập hàng loạt nhiều tệp `.md`, **Xem trước có màu cú pháp**, đếm token và sao chép nhanh. |
| **4** | **Giao Task Agent** | `46* / 54*` · Adaptive | Xây dựng **Quy trình Prompt giao Task Code nhiều bước** cho AI Agent với 4 bộ mẫu chuẩn (**Tính năng mới**, **Sửa lỗi gốc**, **Refactor an toàn**, **Review & Audit**). Đính kèm trực tiếp Rules & Skills từ thư viện, thêm/xóa/đảo thứ tự bước, xem trước màu cú pháp trực tiếp, **sao chép từng bước** hoặc **toàn bộ quy trình**, và **Lưu vào Thư viện Prompts**. |
| **5** | **Workspaces & Sync** | `28* / 72*` · Adaptive | Quản lý 2 cấp: **Global Antigravity (`~/.agents`)** và danh sách **thư mục Dự án local**. **Quét & Nhập từ đĩa** tự động nhận diện `AGENTS.md`, `.agents/rules/` và `.agents/skills/`, ma trận `ToggleSwitch` bật/tắt từng Rule & Skill theo từng Workspace, và **Đồng bộ ra đĩa 1 chạm** có hộp thoại **Xem trước Diff (`Add` / `Modify` / `Delete`)** + ghi nguyên tử an toàn. |
| **6** | **Cài đặt & Chẩn đoán** | Tabbed Hub · 4 Tabs | **Chung & Cập nhật** (Theme Dark/Light/System, Song ngữ `vi-VN` ↔ `en-US`, Auto-Update Engine) · **Sao lưu SQLite** (tạo/khôi phục/xóa, giữ tối đa 5 bản) · **Nhật ký & Chẩn đoán** (xem log Serilog, lọc mức độ, sao chép, **Xóa log**, xuất Diagnostic Bundle `.zip` đã làm sạch secret) · **Kho bí mật (Windows DPAPI)**. |

---

## Kiến trúc 3D Phân tầng (Clean / Hexagonal)

**PromptForge Studio** áp dụng kiến trúc phân tầng **3 chiều** (Tầng hiển thị WinUI 3 → Tầng điều phối & Ports → Lõi miền thuần 0 dependency → Tầng hạ tầng & OS Sandbox), khóa cứng ranh giới biên dịch tự động bằng **`NetArchTest`**:

```text
      ╔══════════════════════════════════════════════════════════════════════════╗
      ║  LAYER 4 · PRESENTATION SHELL (PromptForge.App — WinUI 3 Unpackaged)    ║
      ║  Mica Alt TitleBar · 6 Adaptive Pages · PooledWebViewHost Highlighter   ║
      ║  SemanticTokens (Dark / Light / HighContrast) · Live i18n (vi-VN/en-US) ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  MVVM + IShortcutCapablePage + Guards
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 3 · APPLICATION & PORTS (PromptForge.Application)                ║
      ║  ILibraryRepository · IAntigravityWorkspaceSyncService · ITokenCounter  ║
      ║  ISecretStorePort · IFileSystemGuard · IAppUpdateService                ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  Pure Result<T, AppError>
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 2 · PURE DOMAIN CORE (PromptForge.Domain — 0 External Deps)      ║
      ║  PromptVariableParser · SkillFrontmatterParser · TaskWorkflowCompiler   ║
      ║  FtsQuerySanitizer · MarkdownNormalizer · ErrorCodes (38 codes)         ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲  Hexagonal Port Adapters
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 1 · INFRASTRUCTURE & OS SANDBOX (PromptForge.Infrastructure)     ║
      ║  SQLite WAL+FTS5 (Single-Writer Queue) · AntigravityWorkspaceSyncService║
      ║  Windows DPAPI Secret Vault · FileSystemGuard · Tiktoken (Offline)      ║
      ╚═══════════════════════════════════╦══════════════════════════════════════╝
                                         ╱║╲
      ╔═════════════════════════════════╩═╩═╩════════════════════════════════════╗
      ║  LAYER 0 · LOCAL STORAGE (%LOCALAPPDATA%\PromptForgeStudio\)            ║
      ║  data/promptforge.db (Migrations 0001→0003) · backups/ (<=5) · vault/   ║
      ╚══════════════════════════════════════════════════════════════════════════╝
```

```mermaid
flowchart TB
    subgraph L4["Layer 4 · PromptForge.App (WinUI 3 Shell)"]
        MW["MainWindow (Mica Alt · Adaptive Sidebar · Ctrl+K · Shortcuts)"]
        P1["Prompts & Shared Repo (Web/Mobile/Desktop/AppNative)"]
        P2["Skills (3-Pane Package Studio)"]
        P3["Rules (.agents/rules & AGENTS.md)"]
        P4["Agent Coding Task Workflow Builder"]
        P5["Workspaces & Diff Sync (Global + Projects)"]
        P6["Settings & Diagnostics (4-Tab Hub)"]
        WV["Single PooledWebViewHost (Markdown · YAML · Code Syntax Colors)"]
    end

    subgraph L3["Layer 3 · PromptForge.Application (Ports & Use Cases)"]
        LIB["ILibraryRepository"]
        SYNC["IAntigravityWorkspaceSyncService"]
        SEC["IFileSystemGuard & ISecretStorePort"]
        TOK["ITokenCounterService (Offline)"]
    end

    subgraph L2["Layer 2 · PromptForge.Domain (0 External Dependencies)"]
        PAR["PromptVariableParser & SkillFrontmatterParser"]
        WFC["TaskWorkflowCompiler & Presets"]
        FTS["FtsQuerySanitizer & MarkdownNormalizer"]
    end

    subgraph L1["Layer 1 · PromptForge.Infrastructure (Adapters)"]
        DB["SQLite WAL + FTS5 + Single-Writer Queue (0001→0003)"]
        WS["AntigravityWorkspaceSyncService (Scan · Diff · Atomic Rollback)"]
        VAULT["Windows DPAPI Vault & Diagnostic Scrubber"]
    end

    MW --> P1 & P2 & P3 & P4 & P5 & P6
    P1 & P2 & P3 & P4 --> WV
    P1 & P2 & P3 & P4 & P5 --> LIB
    P2 & P5 --> SYNC
    P1 & P3 & P4 --> TOK
    LIB --> DB
    SYNC --> WS
    WS --> SEC
    P6 --> VAULT
    LIB & SYNC & P4 --> PAR & WFC & FTS
```

---

## Kiểm định Chất lượng & Chỉ số Thực đo

Mọi bản đẩy lên `main` đều được xác minh tự động qua cổng **`scripts/verify.ps1`** và **GitHub Actions CI ([ci.yml](./.github/workflows/ci.yml))**:

| Hạng mục kiểm định | Ngưỡng mục tiêu | Kết quả thực đo | Trạng thái |
| :--- | :--- | :--- | :---: |
| **Release Build (`TreatWarningsAsErrors=true`)** | `0 warning, 0 error` | `0 Warning(s), 0 Error(s)` | PASS |
| **Supply Chain (`NuGetAudit --include-transitive`)** | `0 CVE` | `0 vulnerable packages` (6/6 projects) | PASS |
| **i18n Parity (`vi-VN` ↔ `en-US` ↔ `ErrorCodes`)** | `100%` | **`463 / 463 keys`** khớp tuyệt đối | PASS |
| **XAML Semantic Tokens Gate** | `0 HEX, 0 Emoji, 0 Hardcoded` | `0 violations` (12/12 XAML files) | PASS |
| **Automated Tests (Unit + Integration + `NetArchTest`)** | `100%` | **`88 / 88 PASSED`** (38 Domain + 50 Infra) | PASS |
| **Pooled `WebView2` Instances & CSP Audit** | `<= 1` · `connect-src 'none'` | **`1` instance** · XSS & CSP verified | PASS |
| **Offline Vietnamese Tokenizer (`Tiktoken`)** | `< 30 ms` | **`~1–2 ms`** | PASS |
| **SQLite Concurrency & Query Plan** | `0 SQLITE_BUSY` · `0 FULL SCAN` | `50` concurrent writes PASS · `0 SCAN` | PASS |

---

## Bảo mật & Phòng thủ Đa tầng

- **`FileSystemGuard`:** Chuẩn hóa `Path.GetFullPath()`, khóa chặt ranh giới thư mục Workspace, chặn UNC (`\\`), path traversal (`..\`), fake-prefix và symlink escape (`IO_SYMLINK_BLOCKED`).
- **Atomic Sync & Rollback:** Mọi thao tác đồng bộ ra đĩa (`AGENTS.md`, `.agents/rules/`, `.agents/skills/`) đều bắt buộc xem **Diff Preview** + tick xác nhận, ghi nguyên tử qua `.tmp → File.Move`, tự hoàn tác theo lô nếu gặp khóa tệp và ghi vết vào `audit_logs`.
- **Windows DPAPI Secret Vault:** Mã hóa khóa bí mật bằng `DataProtectionScope.CurrentUser` tại `%LOCALAPPDATA%\PromptForgeStudio\vault\secrets.bin`, không lưu plaintext ra JSON/SQLite/log.
- **Sandboxed Pooled `WebView2`:** Phục vụ hoàn toàn ngoại tuyến qua `https://appassets.local`, CSP `connect-src 'none'; object-src 'none'`, thoát HTML 100% chống XSS.
- **Diagnostic Log Scrubbing:** Xóa sạch API Key, Bearer Token, GitHub Token và tên người dùng Windows trước khi đóng gói Diagnostic Bundle `.zip`.

---

## Phím tắt Desktop chuẩn

| Phím tắt | Tác dụng |
| :--- | :--- |
| `Ctrl + K` | Mở bảng lệnh nhanh **Command Palette** (chuyển màn hình, đổi Theme/Ngôn ngữ, xuất chẩn đoán) |
| `Ctrl + S` | Lưu Prompt / Skill / Rule hiện tại hoặc lưu Quy trình giao Task vào Thư viện Prompts |
| `Ctrl + Shift + C` | Sao chép nhanh Prompt đã điền biến / nội dung Rule / toàn bộ Prompt giao Task Agent |
| `Ctrl + E` | Mở hộp thoại **Diff Preview & Đồng bộ ra đĩa** trên màn hình Workspaces |
| `Delete` | Xóa mục đang chọn (có hộp thoại xác nhận; tự vô hiệu hóa khi đang gõ trong ô nhập liệu) |
| `F5` / `Ctrl + R` | Làm mới dữ liệu màn hình hiện tại |
| `Ctrl + ,` | Mở màn hình **Cài đặt & Chẩn đoán** |
| `Esc` | Xóa nhanh nội dung ô tìm kiếm đang focus |

---

## Cấu trúc Kho mã nguồn

```text
PromptForge Studio/
├── .github/workflows/               # CI Quality Gate (ci.yml) & Windows Release Pipeline (release.yml)
├── assets/branding/                 # Logo SVG/PNG, app.ico & 3D Isometric Hero Banner
├── build/PromptForgeStudio.slnx     # Solution 6 projects (.NET 10 LTS)
├── src/
│   ├── PromptForge.Domain/          # Lõi thuần (0 dep): Entities, Parsers, TaskWorkflowCompiler, ErrorCodes
│   ├── PromptForge.Application/     # Hexagonal Ports (ILibraryRepository, IAntigravityWorkspaceSyncService, ...)
│   ├── PromptForge.Infrastructure/  # SQLite WAL/FTS5 (0001→0003), Antigravity Sync, DPAPI Vault, Tiktoken
│   └── PromptForge.App/             # WinUI 3 Shell, 6 Adaptive Pages, Dialogs, SemanticTokens, PooledWebViewHost
├── tests/
│   ├── PromptForge.Domain.Tests/    # 38 tests (Parsers, Workflow Compiler, NetArchTest)
│   └── PromptForge.Infrastructure.Tests/ # 50 tests (SQLite FTS5, Shared Repo, Antigravity Sync, Security)
├── scripts/                         # verify.ps1, check-i18n.ps1, check-xaml-tokens.ps1, package.ps1, release.ps1
├── Directory.Build.props            # .NET 10, Nullable=enable, TreatWarningsAsErrors=true, NuGetAudit
└── Directory.Packages.props         # Central Package Management (0 CVE)
```

---

## Yêu cầu Hệ thống & Lệnh Phát triển

- **Hệ điều hành:** Windows 10 (`19041+`) / Windows 11 (`x64`)
- **Công cụ:** `.NET 10 SDK` + Windows App SDK `1.8`

```powershell
# 1. Build và chạy ứng dụng (Debug x64)
dotnet build build/PromptForgeStudio.slnx -p:Platform=x64
dotnet run --project src/PromptForge.App/PromptForge.App.csproj -p:Platform=x64

# 2. Chạy toàn bộ 5 cổng kiểm định chất lượng (Release Build + NuGetAudit + i18n + XAML Tokens + 88 Tests)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1

# 3. Đóng gói Portable ZIP (win-x64 Self-Contained)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package.ps1 -Version 2.0.0

# 4. Phát hành tự động qua GitHub Actions Release
git tag v2.0.0
git push origin v2.0.0
```

### Tách biệt Dữ liệu Tĩnh & Động
- **Tài nguyên tĩnh (Read-Only):** `AppContext.BaseDirectory` (`Assets/WebView/`, `Strings/{lang}/Resources.resw`).
- **Dữ liệu người dùng (Read-Write):** `%LOCALAPPDATA%\PromptForgeStudio\` (`data/promptforge.db`, `backups/`, `vault/`, `logs/`, `config.json`, `webview2/`).

---

## Tài liệu Kiến trúc & ADRs

- [CHANGELOG.md](./CHANGELOG.md) — Lịch sử các phiên bản phát hành.
- [docs/00-project-brief.md](./docs/00-project-brief.md) · [docs/02-security-privilege-rbac.md](./docs/02-security-privilege-rbac.md) · [docs/03-database-storage-schema.md](./docs/03-database-storage-schema.md)
- [docs/05-design-system-ui-spec.md](./docs/05-design-system-ui-spec.md) · `docs/adr/ADR-001` → `ADR-005`
