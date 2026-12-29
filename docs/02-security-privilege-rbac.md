# 02 — Security, Privilege Boundary & Supply Chain Policy

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Privilege Mode:** `STANDARD_USER` | **Roles:** `SINGLE_OWNER`

---

## 1. Mô hình quyền & Biên giới lưu trữ (`STANDARD_USER`)

- Ứng dụng chạy hoàn toàn dưới quyền người dùng chuẩn (`STANDARD_USER`), **không yêu cầu UAC Elevation (Administrator)** cho bất kỳ tác vụ nào (kể cả cài đặt Modern Inno Setup `PrivilegesRequired=lowest` và auto-update qua `IAppUpdateService`).
- Toàn bộ dữ liệu cục bộ được cô lập trong thư mục người dùng chuẩn của Windows:
  ```text
  %LOCALAPPDATA%\PromptForgeStudio\
  ├── data\promptforge.db           # SQLite WAL + FTS5
  ├── backups\                      # Tối đa 5 bản sao lưu .db gần nhất
  ├── vault\secrets.bin             # Windows DPAPI Secret Vault
  ├── logs\                         # Rolling structured logs (đã scrub secret)
  ├── updates\                      # Staging cài đặt bản cập nhật (SHA-256 verified)
  ├── webview2-userdata\            # Profile cô lập cho 1 Pooled WebView2
  └── config.json                   # Cấu hình UI/Preferences (không chứa secret)
  ```

---

## 2. OS Secret Vault (`ISecretStorePort`)

- **Bắt buộc:** Mọi thông tin nhạy cảm (OpenAI API Key, Gemini API Key, Claude API Key, GitHub PAT, Custom LLM Bearer Token) phải lưu thông qua **Windows DPAPI (`ProtectedData.Protect` với `DataProtectionScope.CurrentUser`) kết hợp Windows Credential Manager** sau cổng `ISecretStorePort`.
- **Cấm tuyệt đối:**
  - Không lưu plaintext API Key/Token trong `settings.json`, bảng SQLite, file `.env` trong workspace, hay bộ nhớ đệm tạm.
  - Không truyền secret qua tham số dòng lệnh (`command-line arguments`) hoặc ghi ra log / exception message.
  - Trong bộ nhớ runtime, chỉ giải mã ngay tại thời điểm tạo HTTP header trong Adapter của `ILlmProviderPort` / `IKnowledgeSyncService`, không giữ lâu trong thuộc tính ViewModel có thể bị chụp memory/binding.

---

## 3. Bảo mật Hệ thống Tệp (`FileSystemGuard`)

Mọi thao tác đọc repo local (`ILocalRepoScanner`) hoặc xuất file (`Export Bridge`) bắt buộc đi qua `FileSystemGuard`:
1. **Canonicalization:** Chuẩn hóa đường dẫn tuyệt đối bằng `Path.GetFullPath(targetPath)` và kiểm tra bắt đầu chính xác bằng `Path.GetFullPath(allowedRoot) + Path.DirectorySeparatorChar` (so sánh `StringComparison.OrdinalIgnoreCase` trên Windows).
2. **Chống Path Traversal & Symlink Escape:** Từ chối mọi đường dẫn chứa `..` thoát khỏi root, đường dẫn UNC (`\\server\share`), hoặc Reparse Point / Symbolic Link trỏ ra ngoài `allowedRoot` -> trả lỗi `IO_PATH_DENIED`.
3. **Read-Only Scanner:** `ILocalRepoScanner` mở file với `FileMode.Open, FileAccess.Read, FileShare.ReadWrite` và giới hạn kích thước đọc tối đa `512KB/file` cho manifest detection.
4. **Safe Export:** Cấm ghi đè âm thầm. Trước khi ghi bất kỳ file nào đã tồn tại trong `local_repo_path`, hệ thống bắt buộc tính diff và bật `ExportDiffConfirmDialog` để người dùng xác nhận tường minh; ghi toàn bộ hành động vào `audit_logs`.

---

## 4. Bảo mật Cơ sở Dữ liệu (SQLite Injection & Integrity)

- **Parameterized Queries 100%:** Mọi truy vấn SQL (`Microsoft.Data.Sqlite`) bắt buộc dùng tham số `@param` — cấm nối chuỗi SQL dưới mọi hình thức.
- **Dynamic `ORDER BY` Whitelist:** Mọi yêu cầu sắp xếp từ UI phải ánh xạ qua `switch` / `FrozenDictionary<string, string>` sang tên cột cố định được duyệt trước; giá trị lạ trả `VALIDATION_INVALID_SORT`.
- **FTS5 Query Sanitization:** Thoát (escape) các toán tử đặc biệt của FTS5 trước khi truyền chuỗi tìm kiếm người dùng vào mệnh đề `MATCH`.

---

## 5. Bảo mật Knowledge Pack Sync & Compatibility Guard

1. **HTTPS-Only:** Chỉ chấp nhận nguồn đồng bộ `https://` (ngoại lệ duy nhất cho file `.zip` cục bộ do người dùng chọn thủ công qua `FileOpenPicker`).
2. **Version & Compatibility Guard:** Trước khi giải nén hoặc nạp bất kỳ block nào, kiểm tra `manifestVersion` được hỗ trợ và `CurrentAppVersion >= MinAppVersion`. Nếu bản app cũ hơn -> chặn nạp và trả `SYNC_APP_VERSION_OUTDATED`.
3. **Cryptographic Integrity (SHA-256):**
   - Kiểm tra SHA-256 của gói/manifest khớp với trường `sha256`.
   - Kiểm tra `content_hash` SHA-256 cho từng Atomic Block trước khi lưu.
   - Bất kỳ sai lệch nào -> hủy toàn bộ phiên đồng bộ, xóa file tạm, trả `SYNC_HASH_MISMATCH`.
4. **Zip Slip Protection:** Khi giải nén Pack `.zip`, mọi entry đi qua `FileSystemGuard` để chặn đường dẫn tương đối thoát thư mục đích và giới hạn tỷ lệ nén (chống Zip Bomb, tổng dung lượng giải nén tối đa `50MB`).

---

## 6. Phòng thủ 3 Lớp cho AI Knowledge Ingestion (Chống Prompt Injection)

| Lớp phòng thủ | Cơ chế kỹ thuật | Mã lỗi khi vi phạm |
| :--- | :--- | :--- |
| **Lớp 1: Pre-flight Sanitizer** | Chỉ nhận file `.md`/`.txt`, dung lượng `< 2MB` (`2,097,152 bytes`), chuẩn UTF-8. Loại bỏ ký tự điều khiển vô hình (Zero-Width Space, Unicode Bidi Override `U+202E`). Quét heuristic phát hiện mẫu injection lộ liễu (ví dụ cố gắng đóng thẻ delimiter hoặc ép bỏ qua system prompt). | `AI_FILE_TOO_LARGE`, `AI_INJECTION_BLOCKED` |
| **Lớp 2: Isolated Framing & Structured Output** | Bọc toàn bộ nội dung tài liệu trong thẻ XML `<untrusted_document nonce="{random}">...</untrusted_document>` với System Prompt khóa cứng vai trò chỉ trích xuất dữ liệu. Bắt buộc model trả về đúng **JSON Schema (`StagingProposalDto`)** — không thực thi tool/shell từ LLM. | `AI_INJECTION_BLOCKED`, `VALIDATION_SCHEMA_FAILED` |
| **Lớp 3: Deterministic Gate & Human Approval** | Mọi đề xuất sau khi parse JSON phải vượt qua `TemplateSyntaxValidator` (cấm `if/else`) và `GraphValidator` (cấm cycle) rồi mới được đưa vào `knowledge_staging` ở trạng thái **`PENDING`**. Bắt buộc người dùng duyệt tay qua Diff Viewer (Approve/Reject) mới được hợp nhất vào DB chính. | `TEMPLATE_LOGIC_FORBIDDEN`, `RULE_CYCLE_DETECTED` |

---

## 7. Sandbox cho Pooled `WebView2`

Ứng dụng chỉ khởi tạo **duy nhất 1 instance `WebView2`** dùng chung cho 3-Way Diff Viewer và Markdown Syntax Highlight với cấu hình khóa cứng:
- **Virtual Host Offline:** Ánh xạ thư mục tài nguyên tĩnh cục bộ qua `SetVirtualHostNameToFolderMapping("appassets.local", assetsDir, CoreWebView2HostResourceAccessKind.DenyCors)`.
- **Content Security Policy (CSP):** `default-src 'self' https://appassets.local; script-src 'self' https://appassets.local; style-src 'self' 'unsafe-inline' https://appassets.local; connect-src 'none'; img-src 'self' data:; object-src 'none';`
- **Chặn điều hướng ngoài:** Đăng ký `NavigationStarting` — hủy mọi điều hướng không thuộc `https://appassets.local/*` (nếu là link ngoài do user click chủ động, mở bằng trình duyệt mặc định của OS sau khi kiểm tra scheme `https://`).
- **Khóa công cụ & File System:**
  - `AreDevToolsEnabled = false` (bắt buộc ở bản `Release`).
  - `AreDefaultContextMenusEnabled = false`, `IsStatusBarEnabled = false`, `IsBuiltInErrorPageEnabled = false`.
  - Cấm tuyệt đối `AddHostObjectToScript` truy cập `File` hay `Process`. Giao tiếp duy nhất qua `PostWebMessageAsJson` với schema JSON trắng (whitelist `type`: `SET_THEME`, `RENDER_MARKDOWN`, `RENDER_THREE_WAY_DIFF`, `MERGE_ACTION`).

---

## 8. Quy tắc Scrub Secret cho Diagnostic Bundle (`.zip`)

Trước khi ghi log vào gói `Diagnostic Bundle (.zip)`, `DiagnosticLogScrubber` bắt buộc chạy các bộ lọc sau:
- Thay thế mọi chuỗi khớp mẫu API Key (`sk-...`, `AIza...`, `ghp_...`, `github_pat_...`, `Bearer ...`, `x-api-key: ...`) thành `[REDACTED_SECRET]`.
- Thay thế đường dẫn chứa tên người dùng Windows (`C:\Users\<username>\...`) thành `%USERPROFILE%\...`.
- Loại bỏ hoàn toàn trường `Authorization`, `Cookie`, `Set-Cookie` trong log HTTP.
- Không bao giờ đóng gói file `promptforge.db` hay `settings.json` thô vào Diagnostic Bundle.

---

## 9. Supply Chain Security & Append-Only Audit Logs

### 9.1. Cấu hình khóa cứng Build & NuGet
- **Central Package Management (`Directory.Packages.props`):** Đồng bộ 100% phiên bản gói NuGet Stable mới nhất cho toàn Solution (`ManagePackageVersionsCentrally=true`).
- **`Directory.Build.props`:**
  ```xml
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <NuGetAuditLevel>moderate</NuGetAuditLevel>
    <WarningsAsErrors>$(WarningsAsErrors);NU1902;NU1903;NU1904</WarningsAsErrors>
  </PropertyGroup>
  ```
- **Cổng `verify`:** Bắt buộc chạy `dotnet list package --vulnerable --include-transitive` và fail nếu có bất kỳ lỗ hổng mức Moderate/High/Critical nào.

### 9.2. Bảng `audit_logs` (Append-Only)
Mọi hành động nhạy cảm đều ghi 1 dòng bất biến (không có lệnh `UPDATE`/`DELETE` ở tầng Application) vào `audit_logs`:
- `PACK_SYNC_APPLIED`, `PACK_ROLLBACK_EXECUTED`
- `STAGING_APPROVED`, `STAGING_REJECTED`
- `REPO_EXPORT_WRITTEN` (kèm danh sách file tương đối & SHA-256 trước/sau)
- `VAULT_SECRET_UPDATED`, `VAULT_SECRET_DELETED` (chỉ ghi tên provider, **không ghi giá trị secret**)
- `DIAGNOSTIC_BUNDLE_EXPORTED`
