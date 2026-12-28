# Changelog

Tất cả các thay đổi đáng chú ý của **PromptForge Studio** được ghi nhận theo chuẩn [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) và [Semantic Versioning](https://semver.org/).

## [1.0.1] — 2026-12-28 (Phase 6 Stabilization & Phase 7 Brand/Auto-Update/Inno Setup Release)

### Added (Phase 7 — Brand Logo, Production Auto-Update & 1-Click Release Pipeline)
- **Vector-First Brand Logo System (`assets/branding/` & `AppLogoMark.xaml`):** Tạo `logo-master.svg`, `logo-mono.svg`, `scripts/generate-brand-assets.ps1` sinh `app.ico` (7 khung hình `16→256px`), `logo-256/512.png`, 6 ảnh Inno Setup BMP (`100%/150%/200%`), gắn đồng bộ trên Taskbar/Alt+Tab (`AppWindow.SetIcon`), TitleBar, CommandPalette, Settings/About, Inno Setup Wizard và `README.md`.
- **Production Auto-Update Engine (`IAppUpdateService` & `IUpdateCleanupService`):** `System.Text.Json` Source Generator (`UpdateJsonContext`), so sánh chặt `SemVer`, kiểm tra dung lượng đĩa `>= 3×`, tải Atomic `.part` + Retry 3 lần (`1s→2s→4s`) + Streaming `SHA-256`/Size verification, ETag `304 NotModified` caching, Graceful Hand-off (Dirty Guard → `BackgroundTaskRunner.CancelAll()` → SQLite `wal_checkpoint(TRUNCATE)` + `ClearAllPools` → Flush Serilog → Silent Inno Setup `/AUTOUPDATE`), và tự động xóa sạch installer cũ sau khi khởi động lại (`--post-update-cleanup`).
- **Modern Inno Setup (`installer/PromptForge.iss` & `Vietnamese.isl`):** `WizardStyle=modern dynamic`, `PrivilegesRequired=lowest` (0 UAC khi Auto-Update), song ngữ Việt/Anh (`0 warnings` khi biên dịch), khóa cứng `AppId` GUID, giữ nguyên dữ liệu người dùng khi nâng cấp và mặc định Giữ khi gỡ cài đặt.
- **1-Click Release Pipeline (`release.bat` & `scripts/release.ps1`):** Quy trình 9 bước Fail-Fast đồng bộ Version SSoT tại `Directory.Build.props`, chạy `verify.ps1`, publish Self-Contained `win-x64` (`ReadyToRun=true`), biên dịch Inno Setup, sinh `latest.json` (UTF-8 no-BOM LF), `SHA256SUMS.txt`, CycloneDX `bom.cdx.json` và tự kiểm chứng ngược SHA-256/Size.
- Gỡ bỏ hoàn toàn tàn dư Velopack khỏi `scripts/package.ps1`.

### Consolidated & Cleaned (Phase 6)
- **Unified Background Task Runner (`IBackgroundTaskRunner`):** Hợp nhất toàn bộ `Pack Sync`, `Tech Radar`, `AI Ingestion` và `Rollback` vào cùng một nguồn trạng thái toàn cục (`ActiveTasksChanged`), gắn trực tiếp lên `TitleBar.SyncStatusBadge` và hỗ trợ hủy độc lập từng tác vụ.
- **Unified Diff Protocol (`PooledWebViewHost`):** Chuyển `ThreeWayMergeDialog` sang dùng chung `PooledWebViewHost` (`RENDER_THREE_WAY`) thay vì 3 `TextBox` riêng lẻ; nâng cấp `Assets/WebView/viewer.js` sang thuật toán **LCS Diff** chuẩn; truyền nội dung file thật cho `ExportDiffConfirmDialog` (bao gồm `AGENTS.md`, `CLAUDE.md`).
- **Dead Code & i18n Cleanup:** Loại bỏ 13 thuộc tính không dùng trong `MainViewModel`, xóa control chết `StudioProgressBanner`, xóa 6 khóa `.resw` thừa và i18n hóa toàn bộ chuỗi cứng còn sót lại (`vi-VN` $\leftrightarrow$ `en-US` khớp 100%).

### Fixed
- **Theme, Popups & WebView2 Sync:**
  - Gỡ bỏ `RequestedTheme="Dark"` hardcode trong `App.xaml`; bổ sung token hình khối `RadiusSm/Md/Lg/Xl` & `AppBorderThickness(1)` trong `Themes/SemanticTokens.xaml`.
  - Đồng bộ `RequestedTheme` cho toàn bộ 7 Dialog qua `DialogService.ShowTrackedDialogAsync` và chuyển các control C# sang `ThemeBrushResolver` (Dark / Light / HighContrast).
  - Sửa lỗi chớp trắng `WebView2` bằng `DefaultBackgroundColor`, bổ sung hỗ trợ `high-contrast` (`forced-colors: active`) và chuyển hàng đợi thông điệp sang `Queue<string>`.
  - Sửa lỗi `DialogService.ShowConfirmAsync` ghi đè `DefaultButton = Primary` trên hộp thoại Danger.
  - Bổ sung `InputNonClientPointerSource` `Passthrough` cho `CommandPaletteTrigger` và `SyncStatusButton` trên Custom TitleBar; hỗ trợ trạng thái `Window Inactive`.
  - Chặn toàn bộ phím tắt toàn cục (`Ctrl+K/S/E/N/,`, `F5`, `Delete`) khi đang mở `ContentDialog` và mở rộng guard cho `Delete` trên mọi control nhập liệu.
  - Sửa lỗi double-scroll dọc tại `SettingsDiagnosticsPage`; bổ sung đủ 5 UI states trên `KnowledgeHubPage`, `CmsPage`, `SettingsDiagnosticsPage`; bảo toàn bộ lọc/sắp xếp khi đổi nóng `vi` $\leftrightarrow$ `en`.
  - Tránh hiển thị chồng chéo `Toast` + `ErrorStatePanel` cho cùng lỗi `AI_KEY_MISSING`, giới hạn tối đa 3 toast xếp chồng và chống trùng lặp trên `ToastHost`.
- **Core Engine, Concurrency, DB & Sync:**
  - Sửa `DeterministicRuleEngine.TopologicalSortBlocks` tie-breaker cuối theo `BlockId` tránh mất block khi trùng `Slug`.
  - Sửa `CrossPhaseContractLinter` nhận diện mã lỗi tùy chỉnh `ERR_*` khai báo trong Phase 0, loại trừ fenced code blocks ở Rules A/B/C và bắt `RegexMatchTimeoutException`.
  - Triển khai đầy đủ nhánh phê duyệt `LOGIC_RULE` (kèm kiểm tra chu trình DAG) trong `SqliteKnowledgeRepository.ResolveStagingItemAsync`.
  - Sửa `BackupRetentionManager.PruneOldBackups` sắp xếp theo thời gian thực (`LastWriteTimeUtc` + timestamp prefix) thay vì tên lý do.
  - Sửa `GeminiLlmAdapter` & `OpenAiCompatibleLlmAdapter` xử lý an toàn phản hồi mảng rỗng (`candidates`/`choices`) không văng ngoại lệ.
  - Sửa race condition trong `PromptStudioViewModel` (immutable config snapshot trước `Task.Run` + kiểm tra `_compileSequenceId` ngay trong UI dispatcher callback) và thêm `_searchSequenceId` cho `CmsViewModel`.
  - Khóa cứng `Dual Dirty State Guard` (giữ nguyên trang khi Save thất bại; chặn chuyển block/tab con khi đang sửa dở ở CMS).
  - Nối hoàn chỉnh `ProjectsPage.RestoreSnapshotToStudio` và cập nhật `ActiveProjectBadge` khi xóa dự án đang mở.
  - Đọc động phiên bản ứng dụng từ `AssemblyInformationalVersion` thay vì hardcode `"1.0.0"`.

### Verification & Tests
- Bổ sung Regression Tests cho DAG self-cycle/determinism, Cross-Phase Linter, Monotonic Sequence Guard, Backup mixed-reason, Staging `LOGIC_RULE`, LLM empty response, SQLite concurrency (0 `SQLITE_BUSY`), `EXPLAIN QUERY PLAN` (`>= 1.000` blocks, 0 Full Table Scan), Tiktoken `< 30ms` và WebView2 Sandbox CSP.
- Nâng cấp `scripts/qa-soak-test.ps1` và `MainWindow.RunQaSoakAsync` lên **50 chu kỳ** kèm kiểm định chặt Cold Start `< 1.5s`, RAM `< 250MB`, RAM drift `< 15MB`, `WebView2 <= 1` và `HandleCount`.

## [1.0.0] — 2026-12-27 (MVP Release)
- Ra mắt nền tảng **PromptForge Studio** (`.NET 10 LTS` + `WinUI 3 Unpackaged`) gồm 5 màn hình chính (`Prompt Studio`, `Knowledge Hub`, `Block & Rule CMS`, `Projects`, `Settings & Diagnostics`), Deterministic DAG Rule Engine, Offline Tokenizer (`Microsoft.ML.Tokenizers`), SQLite WAL + FTS5, 3-Tier Knowledge Sync & Rollback, Windows DPAPI Secret Vault và Export Bridge.
