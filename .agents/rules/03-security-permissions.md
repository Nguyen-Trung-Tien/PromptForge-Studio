# Rule 03 — Security, Secret Vault, Sandboxing & File Permission Matrix

## 1. Bảo mật Dữ liệu & Tích hợp
- **OS Secret Vault (`ISecretStorePort`):** Mọi API Key (OpenAI, Gemini, Claude, GitHub Token) bắt buộc lưu qua **Windows DPAPI** (`ProtectedData.Protect` lưu tại `%LOCALAPPDATA%\PromptForgeStudio\vault\secrets.bin`). Cấm lưu plaintext trong JSON, SQLite, `.env`, hay ghi ra log.
- **`FileSystemGuard`:** Mọi thao tác đọc repo local (`ILocalRepoScanner`) hoặc xuất file (`Export Bridge`) phải đi qua `FileSystemGuard` (`Path.GetFullPath()` + root-boundary check + chặn symlink escape -> `IO_PATH_DENIED`). Ghi đè repo local bắt buộc hiện `ExportDiffConfirmDialog` và ghi `audit_logs`.
- **SQLite Safety:** 100% Parameterized Queries (`@param`); whitelist cột `ORDER BY`; escape truy vấn FTS5.
- **Pack Sync Integrity:** Chỉ tải HTTPS (hoặc `.zip` local do user chọn); kiểm tra `manifestVersion`, `minAppVersion` (`SYNC_APP_VERSION_OUTDATED`), SHA-256 manifest + per-block `content_hash` (`SYNC_HASH_MISMATCH`), và chống Zip Slip.
- **Pooled `WebView2` Sandbox:** Chỉ phục vụ tài nguyên nội bộ qua `https://appassets.local`; CSP `connect-src 'none'`; `AreDevToolsEnabled = false` ở bản Release; chặn mọi điều hướng ra URL ngoài; cấm expose FileSystem/Process Host Objects.
- **AI Ingestion 3-Layer Defense:** Giới hạn `< 2MB` (`AI_FILE_TOO_LARGE`); lọc ký tự ẩn & dấu hiệu Prompt Injection (`AI_INJECTION_BLOCKED`); bọc XML untrusted delimiter + JSON Schema Structured Output; chạy `TemplateSyntaxValidator` + `GraphValidator` trước khi đưa vào `knowledge_staging` (`PENDING`) duyệt tay.
- **Diagnostic Log Scrubbing:** Xóa sạch 100% API Key, Bearer Token, GitHub Token và Windows username trước khi xuất `Diagnostic Bundle (.zip)`.
- **Supply Chain (`NuGetAudit`):** Central Package Management (`Directory.Packages.props`), `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`, fail build trên `NU1902;NU1903;NU1904`, chạy `dotnet list package --vulnerable --include-transitive` trong cổng `verify`.

---

## 2. File Permission Matrix (4 Tier — Khóa cứng cho mọi AI Agent)

| Tier | Quyền hạn | Đường dẫn áp dụng | Quy tắc bắt buộc |
| :--- | :--- | :--- | :--- |
| **Tier 1** | **Read / Write** | `src/`, `docs/`, `tests/`, `Strings/` | Khu vực phát triển bình thường theo kế hoạch từng Phase. |
| **Tier 2** | **Create-Only** | `src/PromptForge.Infrastructure/Database/Migrations/` | **CHỈ được tạo file migration mới** tăng dần (`0002_...sql`). **CẤM TUYỆT ĐỐI sửa hoặc xóa** file migration cũ. |
| **Tier 3** | **Read-Only** *(trừ khi user yêu cầu rõ)* | `.agents/rules/`, `Directory.Build.props`, `Directory.Packages.props`, `.github/workflows/` | Không tự ý thay đổi quy tắc quản trị, cấu hình `NuGetAudit` hay CI nếu người dùng chưa phê duyệt tường minh. |
| **Tier 4** | **Deny-All** | `.env`, `.env.local`, `*.pfx`, `*.snk`, `*.pem`, `*.key`, private keys | **CẤM đọc, ghi, in ra log, trích dẫn hoặc hardcode** dưới mọi hình thức. |
