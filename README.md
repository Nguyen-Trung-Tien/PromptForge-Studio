# PromptForge Studio

**PromptForge Studio** là ứng dụng Desktop Windows bản địa (`.NET 10 LTS` + `WinUI 3 Unpackaged`) hoạt động theo nguyên lý **Offline-First**, **Deterministic DAG Rule Engine**, **SQLite WAL + FTS5**, và **3-Tier Knowledge Update System** để biên dịch, kiểm lỗi chéo Phase và quản trị bộ Prompt kỹ thuật cho dự án phần mềm.

---

## Kiến trúc & Tính năng cốt lõi
- **5-Project Clean / Hexagonal Architecture:** `Domain` (0 dependency ngoài) → `Application` → `Infrastructure` → `App` (WinUI 3) → `Tests` (`NetArchTest` khóa biên giới).
- **5 Màn hình chính:**
  1. **Prompt Studio (`35% / 65%`):** Data-Driven Smart Wizard đọc từ `manifest_json`, DAG Rule Engine real-time, Tech Radar badges, `ThemeAdvisorDialog` (Bước 0.5, kiểm chứng WCAG 2.1 AA), Dynamic Phase Tabs, Debounced Live Compile (`180ms` + Monotonic Sequence), `PooledWebViewHost` (`https://appassets.local`), Offline Tokenizer (`o200k_base` / `cl100k_base`), Cross-Phase Contract Linter.
  2. **Knowledge Hub (`30% / 70%`, 3 Tabs):** Đồng bộ Pack (SHA-256 + `minAppVersion` + 1-Click Rollback), Live Tech Radar (TTL `24h`, Force Refresh), AI Ingestion (3 lớp phòng thủ chống Prompt Injection, `< 2MB`, BYOK hoặc Local Ollama) + 3-Way Staging Diff Reviewer & `ThreeWayMergeDialog`.
  3. **Block & Rule CMS (`35% / 65%`):** Tìm kiếm toàn văn SQLite FTS5 (`FtsQuerySanitizer` an toàn với `.NET`, `C#`, dấu ngoặc kép, tiếng Việt có dấu), chỉnh sửa `user_block_overrides` tách biệt `prompt_blocks` gốc, quản trị `logic_rules` kiểm tra chu trình DAG và **Dry-Run Rule Simulator**.
  4. **Projects & Dynamic Phase Tracker:** `VirtualizedListPane`, Local Repo Scanner (`BROWNFIELD_UPGRADE`, Read-Only qua `FileSystemGuard`), `IConfigUpcaster`, checklist Definition of Done (`phase_checklist_json`), lịch sử `compiled_runs` và **Export Bridge** (`.zip` & ghi trực tiếp Repo Local qua `ExportDiffConfirmDialog` với hoàn tác theo lô khi gặp `IO_FILE_LOCKED`).
  5. **Settings & Diagnostics:** OS Secret Vault (Windows DPAPI — 0 plaintext sau khi lưu), Local Ollama/LM Studio, đổi nóng Theme (`Dark`/`Light`/`System`) & Ngôn ngữ (`vi-VN` ↔ `en-US`), `BackupRetentionManager` (tối đa 5 bản `.db`), Serilog Log Viewer và **Export Diagnostic Bundle (`.zip`)** đã scrub 100% secret/username.
- **Native Desktop UX:** Custom TitleBar Mica Alt, `CommandPalette` (`Ctrl+K`), Dual Dirty State Guard (chặn cả chuyển tab lẫn `AppWindow.Closing`), phím tắt (`Ctrl+K`, `Ctrl+N`, `Ctrl+S`, `Ctrl+Shift+C`, `Ctrl+E`, `F5`, `Esc`), 100% dữ liệu động lưu tại `%LOCALAPPDATA%\PromptForgeStudio\` (an toàn trong thư mục cài đặt Read-Only).

---

## Yêu cầu hệ thống & Lệnh phát triển
- **OS:** Windows 10 (19041+) / Windows 11 (`x64`)
- **SDK:** `.NET 10 SDK` + Windows App SDK 1.8

```powershell
# Kiểm tra môi trường
.\scripts\preflight.ps1

# Chạy bản phát triển (Debug)
.\scripts\dev.ps1

# Chạy toàn bộ 5 cổng chất lượng (Build Release 0 warning + NuGetAudit + i18n Parity + XAML Token Gate + Tests)
.\scripts\verify.ps1

# Đóng gói phát hành Self-Contained (win-x64 + Portable .zip + Velopack staging)
.\scripts\package.ps1 -Version 1.0.0

# Chạy bài Soak Test 30 lượt chuyển trang trên bản Publish trong thư mục Read-Only
.\scripts\qa-soak-test.ps1 -Version 1.0.0
```

---

## Cấu trúc Knowledge Pack (`manifest.json`)
```json
{
  "manifestVersion": "1.0",
  "packId": "pack_core_v1",
  "packVersion": "1.0.0",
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
- **Tài nguyên tĩnh (Read-Only):** Đọc từ `AppContext.BaseDirectory` (`Assets/WebView/`, `Strings/{lang}/Resources.resw`).
- **Dữ liệu động (Read-Write):** 100% ghi tại `%LOCALAPPDATA%\PromptForgeStudio\` (`promptforge.db`, `backups/`, `logs/`, `config.json`, `secrets.bin`, `webview2/`).
