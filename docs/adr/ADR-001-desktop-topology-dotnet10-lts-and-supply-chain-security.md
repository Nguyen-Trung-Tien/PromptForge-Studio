# ADR-001: Desktop Topology, .NET 10 LTS, Supply Chain Security & Distribution Strategy

- **Trạng thái:** `ACCEPTED`
- **Ngày chốt:** `2026-12-28`

## 1. Bối cảnh (Context)
PromptForge Studio hướng tới nhóm kỹ sư sử dụng Windows 11 cần một công cụ Desktop nhanh (Cold Start `< 1.5s`, Compile `< 50ms`, RAM `< 250MB`), hoạt động 100% offline-first cho tác vụ cốt lõi, chạy dưới quyền `STANDARD_USER` và dễ dàng cập nhật định kỳ mà không cần hạ tầng server trung gian (`INFRA_MODE: NONE`).

## 2. Quyết định (Decision)
1. **Topology:** `LOCAL_EMBEDDED` — toàn bộ Core Services, SQLite WAL/FTS5, Single-Writer Queue và Background Task Runner chạy nội bộ trong cùng tiến trình ứng dụng. Dữ liệu người dùng lưu chuẩn tại `%LOCALAPPDATA%\PromptForgeStudio\`.
2. **Runtime & UI Stack:** **C# `.NET 10 LTS`** (Latest Stable LTS — cấm `.NET 8/9` đã EOL hoặc Preview/STS) kết hợp **WinUI 3 (Windows App SDK Stable)** và **`CommunityToolkit.Mvvm` Source Generators** theo cấu trúc **5-Project Clean/Hexagonal Solution** (`Domain`, `Application`, `Infrastructure`, `App`, `Tests`).
3. **Supply Chain Security:**
   - Bắt buộc Central Package Management (`Directory.Packages.props`).
   - Khóa cứng trong `Directory.Build.props`: `Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`, fail build trên `NU1902;NU1903;NU1904`.
   - Cổng `verify` bắt buộc chạy `dotnet list package --vulnerable --include-transitive`.
4. **Chiến lược phân phối & Auto-Update:** Chọn **Velopack (Unpackaged Self-Contained)** làm phương án chính (đóng gói kèm runtime `.NET 10` + Windows App SDK, cập nhật delta qua GitHub Releases).

## 3. Phân tích Trade-off: Velopack (Unpackaged) vs MSIX + App Installer (Packaged)

| Tiêu chí | **Velopack (Unpackaged Self-Contained) — ĐÃ CHỌN** | MSIX + App Installer (Packaged) |
| :--- | :--- | :--- |
| **Yêu cầu Code-Signing** | Không chặn cài đặt sideload; có thể ký EV sau khi thương mại hóa. | Bắt buộc chứng chỉ ký số tin cậy (EV hoặc cài Root Cert thủ công) để sideload ngoài Microsoft Store. |
| **Quyền người dùng** | Cài đặt 100% per-user dưới `STANDARD_USER`, không cần UAC. | Hỗ trợ per-user nhưng có rào cản cài đặt chứng chỉ cần Admin khi chưa lên Store. |
| **Cơ chế Auto-Update** | Hỗ trợ Delta Updates siêu nhẹ (~2–5MB) trực tiếp từ GitHub Releases, cài nền êm ái. | Hỗ trợ App Installer `.appinstaller` nhưng phụ thuộc Windows App Installer service và hạ tầng hosting chuẩn MIME. |
| **Truy cập Repo Local** | Truy cập trực tiếp mượt mà (kiểm soát chặt bằng `FileSystemGuard`), không vướng ảo hóa đường dẫn AppContainer. | VFS / AppContainer đôi khi gây ma sát khi đọc/ghi thư mục `.agents/` của repo ngoài. |
| **Kích thước bộ cài** | Lớn hơn ở lần tải đầu (~75–95MB self-contained), nhưng hoàn toàn độc lập với runtime trên máy khách. | Tương đương khi self-contained; lợi thế gỡ cài đặt sạch cấp OS và phân phối qua Microsoft Store. |

## 4. Hệ quả (Consequences)
- **Tích cực:** Phát hành nhanh qua GitHub Releases, không phụ thuộc cài sẵn `.NET 10` trên máy người dùng, giữ ổn định `%LOCALAPPDATA%\PromptForgeStudio\` xuyên suốt mọi lần auto-update.
- **Cần quản trị:** Phải tự triển khai Single-Instance Named Mutex và Safe Uninstaller cleanup (Velopack hỗ trợ hook `OnBeforeUninstallFastCallback`).
