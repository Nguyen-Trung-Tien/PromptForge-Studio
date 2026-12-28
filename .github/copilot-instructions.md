# GitHub Copilot Instructions — PromptForge Studio

Mọi đề xuất mã nguồn và tài liệu trong kho mã nguồn **PromptForge Studio** phải tuân thủ tuyệt đối bộ quy tắc tại [`AGENTS.md`](../AGENTS.md) và `.agents/rules/`:

- **Kiến trúc (`.agents/rules/00-architecture.md`):** 5-project Clean/Hexagonal (`.NET 10 LTS` + WinUI 3). `PromptForge.Domain` không được import WinUI, `CommunityToolkit.Mvvm`, hay `Microsoft.Data.Sqlite`. Core Services trả `Result<T, AppError>` với mã thuộc `ErrorCodes`, không trả chuỗi lỗi cứng cho user.
- **Chuẩn code & Threading (`.agents/rules/01-code-standards-threading.md`):** `Nullable=enable`, `TreatWarningsAsErrors=true`, cấm `.Result`/`.Wait()`, truyền `CancellationToken`, ghi SQLite qua `ISqliteWriteQueue`, chỉ dùng 1 Pooled `WebView2`.
- **WinUI 3 Anti-Slop (`.agents/rules/02-desktop-ui-anti-slop.md`):** Cấm hardcode mã màu HEX trong Page/UserControl; 0 Emoji (100% Fluent System Icons); hỗ trợ đủ 5 trạng thái UI và phím tắt desktop.
- **Bảo mật & Phân quyền 4 Tier (`.agents/rules/03-security-permissions.md`):** DPAPI Secret Vault, `FileSystemGuard`, SHA-256 Pack Sync, WebView2 Sandbox, 3-Layer AI Prompt-Injection Defense, `NuGetAudit`, cấm sửa/xóa `database/migrations/` cũ và cấm chạm tệp Tier 4 (`.env`, `.pfx`, `.snk`, private keys).
- **Cổng `verify` (`.agents/rules/04-git-quality-gates.md`):** Conventional Commits; luôn đảm bảo build + `dotnet list package --vulnerable --include-transitive` + `i18n:check` + test xanh.
