# ADR-004: Async Threading, SQLite Single-Writer Queue & Pooled Sandboxed WebView2

- **Trạng thái:** `ACCEPTED`
- **Ngày chốt:** `2026-12-28`

## 1. Bối cảnh (Context)
Ứng dụng Desktop kết hợp nhiều tác vụ nền đồng thời (Live Tech Radar, Knowledge Pack Sync, AI Ingestion, Local Repo Scan) cùng giao diện tương tác real-time (Live Prompt Compiler, 3-Way Diff Viewer). Hai lỗi kinh điển trên Desktop WinUI 3 là: (1) treo UI Thread hoặc `SQLITE_BUSY` do ghi đồng thời; (2) phình RAM > 500MB và rò rỉ handle do khởi tạo nhiều `WebView2` trên từng tab/dialog.

## 2. Quyết định (Decision)
1. **Non-Blocking UI Thread Discipline:**
   - Cấm tuyệt đối `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trên UI Thread.
   - Toàn bộ I/O (SQLite, FileSystem, HTTP, Tokenizer cho văn bản lớn) chạy `async/await` với `ConfigureAwait(false)` ở tầng `Application`/`Infrastructure`.
   - Mọi tác vụ nền bắt buộc nhận `CancellationToken` và nối trực tiếp tới nút **Hủy (Cancel)** trên `ProgressBanner`.
2. **Single-Writer Queue (`Channel<T>`) trên SQLite WAL:**
   - Toàn bộ lệnh ghi (`INSERT`/`UPDATE`/`DELETE`) đi qua `ISqliteWriteQueue` dùng `Channel<WriteOperation>` không giới hạn, được xử lý tuần tự bởi **1 consumer loop duy nhất** giữ 1 write connection mở ổn định.
   - Toàn bộ lệnh đọc (`SELECT`) thực thi song song qua các read-only connections tận dụng cơ chế WAL snapshot isolation.
3. **Single Pooled & Sandboxed `WebView2`:**
   - Ứng dụng giữ **duy nhất 1 instance `WebView2`** (`WebView2HostService`), tái sử dụng (re-parent) giữa Prompt Studio Preview, Knowledge Hub 3-Way Diff và `ExportDiffConfirmDialog` / `ThreeWayMergeDialog`.
   - Bên trong sử dụng bundle tĩnh offline nhẹ (**CodeMirror 6 / diff engine + Prism/Highlight.js**) phục vụ qua `SetVirtualHostNameToFolderMapping("appassets.local", ...)` thay vì Monaco nặng RAM, giúp giữ tổng RAM `< 250MB`.
   - Khóa Sandbox: tắt DevTools ở bản Release, chặn điều hướng ngoài `https://appassets.local/*`, CSP `connect-src 'none'`, đồng bộ theme Dark/Light/High-Contrast tức thì qua `PostWebMessageAsJson`.
4. **Resource & Event Hygiene:** Mọi `ViewModel` / `Page` tuân thủ quy tắc hủy đăng ký `EventHandler` trong `Unloaded`, `Dispose()` mọi `CancellationTokenSource`, `IDisposable` và giải phóng `WebView2` khi đóng ứng dụng.

## 3. Hệ quả (Consequences)
- **Tích cực:** Triệt tiêu hoàn toàn `SQLITE_BUSY`, giữ UI mượt 60fps, giữ RAM `< 250MB` và Cold Start `< 1.5s` (khởi tạo ấm `WebView2` sau khi First Frame đã hiển thị).
- **Trade-off:** Phải quản lý cẩn thận trạng thái re-parent của 1 `WebView2` duy nhất khi mở `ExportDiffConfirmDialog` đè lên Prompt Studio (giải quyết bằng `WebView2Lease` token trả lại slot cũ ngay khi dialog đóng).
