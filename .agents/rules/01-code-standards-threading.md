# Rule 01 — C# .NET 10 Code Standards, Async Threading & Resource Hygiene

## 1. Compiler & Static Safety
- Runtime mục tiêu duy nhất: **`.NET 10 LTS`** (Latest Stable LTS — cấm `.NET 8/9` EOL hoặc Preview/STS).
- Bật cứng trong `Directory.Build.props`:
  - `<Nullable>enable</Nullable>`
  - `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`
- Cấm dùng `#pragma warning disable` để che lỗi compiler/analyzer trừ khi có lý do kiến trúc được ghi chú rõ ràng.
- Dùng `CommunityToolkit.Mvvm` Source Generators (`[ObservableProperty]`, `[RelayCommand]`) cho toàn bộ ViewModels.

## 2. Async / Threading Discipline (Zero UI Freeze)
- **Cấm tuyệt đối** gọi `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` trên UI Thread hoặc trong bất kỳ ViewModel/Service bất đồng bộ nào.
- Mọi phương thức I/O (SQLite, FileSystem, HTTP, Tokenizer cho chuỗi dài, Local Repo Scan) bắt buộc là `async Task<...>` và nhận `CancellationToken ct`.
- Trong `PromptForge.Application` và `PromptForge.Infrastructure`, luôn dùng `.ConfigureAwait(false)`.
- Mọi tác vụ nền dài (Pack Sync, Tech Radar, AI Ingestion, Repo Scan, Diagnostic Export) phải hỗ trợ hủy qua `CancellationToken` nối với nút **Hủy** trên `ProgressBanner`.

## 3. SQLite Single-Writer Queue
- Mọi lệnh ghi SQLite (`INSERT`/`UPDATE`/`DELETE`) **bắt buộc đi qua `ISqliteWriteQueue`** (`Channel<T>`) để tuần tự hóa trên 1 writer loop duy nhất; cấm mở write transaction trực tiếp từ nhiều background tasks.
- Mọi connection SQLite phải bật: `PRAGMA journal_mode=WAL;`, `PRAGMA synchronous=NORMAL;`, `PRAGMA foreign_keys=ON;`, `PRAGMA busy_timeout=5000;`.

## 4. Memory, Handle & Pooled `WebView2` Lifecycle
- Chỉ tồn tại **duy nhất 1 instance `WebView2`** toàn ứng dụng (quản lý qua `WebView2HostService` với cơ chế `WebView2Lease`). Cấm khởi tạo `new WebView2()` trực tiếp trong từng Page/Dialog.
- Mọi `Page`/`UserControl` phải hủy đăng ký toàn bộ `EventHandler` trong `Unloaded`.
- Mọi `CancellationTokenSource`, `Stream`, `SqliteConnection`, `HttpResponseMessage` phải được giải phóng đúng cách (`using` / `await using` / `IDisposable`).
- Mục tiêu bộ nhớ: giữ Working Set `< 250MB` và Cold Start `< 1.5s`.
