# Rule 02 — Desktop WinUI 3 UI Standards & Anti-Slop Rules

## 1. Semantic ResourceDictionary Tokens (Cấm Hardcode HEX)
- **CẤM TUYỆT ĐỐI hardcode mã màu HEX** (`#0D1117`, `#FFFFFF`, v.v.) trong bất kỳ file `Page`, `UserControl` hay `Dialog` XAML nào.
- 100% màu sắc phải bind qua `ThemeResource` khai báo tập trung trong `Themes/SemanticTokens.xaml` (hỗ trợ đầy đủ **Dark Default**, **Light**, **High-Contrast** và **Window Inactive**).
- **Mica Alt Placement:** Chỉ dùng Mica Alt cho **Custom TitleBar** và **Navigation Sidebar** (có fallback về `AppSurface1Brush` Solid khi OS tắt Transparency). **Cấm đặt `Background` đục** lên Root Grid chứa TitleBar/NavigationView làm che mất `MicaBackdrop`. Mọi vùng làm việc (Wizard, Preview, 3-Way Diff, DataGrid, Editor) phải dùng nền **Solid Elevation**.
- Đồng bộ theme WinUI 3 <-> Pooled `WebView2` tức thì qua JSON `WebMessage` (`SET_THEME`) — 0 white flash.

## 2. Typography, Icons & Anti-Slop
- **0 Emoji tuyệt đối** trong toàn bộ giao diện sản phẩm. Sử dụng **100% Fluent System Icons** (`Segoe Fluent Icons`).
- Fonts: `Segoe UI Variable` (UI) + `Cascadia Code` (Markdown/JSON/Diff/Codes/Token Count) — dùng `{StaticResource AppMonoFont}`, cấm `new FontFamily(...)` hardcode.
- Bắt buộc `Typography.NumeralAlignment="Tabular"` (`tabular-nums`) cho mọi con số biến động.
- Tương phản tối thiểu đạt **WCAG 2.1 AA** (`>= 4.5:1` chữ thường, `>= 3:1` UI/chữ lớn), bao gồm cả cặp `AppTextOnAccentBrush` trên `AppBrandAccentBrush` (Normal & Hover). **Cấm dùng `Opacity < 1`** để làm mờ chữ phụ — bắt buộc dùng `AppTextMutedBrush`.

## 3. Anti-Double-Scroll, Multi-DPI & Virtualization
- **0 double scroll dọc, 0 tràn ngang** tại `MinWidth=1024`, `MinHeight=680` trên mọi mức DPI (`100%`, `125%`, `150%`, `200%`).
- Không bao giờ bọc `ScrollViewer` ở khung Root; mỗi pane Split-Pane (`35%/65%` Studio, `30%/70%` Knowledge Hub) chỉ có 1 trục cuộn dọc nội bộ.
- **UI Virtualization bắt buộc** cho mọi danh sách có thể `> 50` phần tử (`ListView` / `ItemsRepeater` bind `ItemsSource` + `DataTemplate`; cấm `StackPanel` trong `ScrollViewer` và **cấm gọi `ListView.Items.Clear()`** để dựng lại danh sách trong `PropertyChanged` gây mất vị trí cuộn & mất selection highlight).
- Khôi phục tọa độ cửa sổ an toàn khi tháo màn hình phụ (`DisplayArea.GetFromRect`).

## 4. 5 Trạng thái UI, Motion & Ergonomics
- Mọi màn hình chính phải triển khai đủ **5 trạng thái UI**:
  1. Loading Skeleton
  2. Empty + CTA
  3. Filtered Empty + nút Reset
  4. Error (`error.code` đã i18n + nút Copy `correlationId` + nút Retry)
  5. Populated + `ProgressBanner` có nút **Hủy** cho tác vụ nền
- **Dirty State Guard** bắt buộc khi rời màn hình/đóng app lúc có dữ liệu chưa lưu.
- **Native Tab & i18n Hygiene:** Dùng `SelectorBar` / `TabView` cho điều hướng tab (không dùng `Button` đổi style); cấm tái sử dụng key `.resw` của màn hình khác cho Empty/Filtered state và cấm hiển thị raw enum nội bộ cho người dùng.
- Motion `150–250ms`, tôn trọng `UISettings.AnimationsEnabled`.
- Phím tắt chuẩn bắt buộc: `Ctrl+K`, `Ctrl+S`, `Ctrl+Shift+C`, `Ctrl+E`, `Ctrl+R`/`F5`, `Ctrl+,`, `Esc`.
