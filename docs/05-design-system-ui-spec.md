# 05 — Design System & WinUI 3 Desktop UI Specification

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Chống giao diện đại trà (Anti-Slop):** Khóa cứng 100% Semantic Tokens, Typography, Mica Alt, Anti-Scroll, 0 Emoji và Desktop Ergonomics.

---

## 1. Phong cách UI & Khóa cứng Semantic Tokens

- **Backbone:** `Dark Mode Elevation UI` (Default)
- **Accent:** `Glassmorphism 2.0 / Mica Alt` — **CHỈ áp dụng tại Custom TitleBar & Navigation Sidebar**. Toàn bộ vùng làm việc chuyên sâu (Wizard, Markdown Preview, 3-Way Diff Viewer, Virtualized DataGrid, Editor) **bắt buộc dùng bề mặt phẳng Solid Elevation** để đảm bảo độ tương phản đọc chữ cao nhất và không gây rối thị giác.
- **Mica Fallback:** Khi người dùng tắt hiệu ứng trong suốt trong Windows Settings (`Transparency effects = Off`) hoặc ở chế độ High Contrast, TitleBar & Sidebar tự động chuyển sang `Surface 1` Solid không lỗi viền.
- **Quy tắc XAML tuyệt đối:** **CẤM hardcode bất kỳ mã màu HEX nào trong Page/UserControl.** 100% màu sắc phải bind qua `ThemeResource` trong `Themes/SemanticTokens.xaml`.

### 1.1. Bảng Semantic ResourceDictionary Tokens (WCAG 2.1 AA Verified)

| Semantic Token Key (`ThemeResource`) | Dark Mode (Default) | Light Mode | High-Contrast Mapping | Tỷ lệ tương phản mục tiêu |
| :--- | :--- | :--- | :--- | :--- |
| `AppCanvasBrush` | `#0D1117` | `#F6F8FA` | `SystemColorWindowBrush` | Nền chính |
| `AppSurface1Brush` | `#161B22` | `#FFFFFF` | `SystemColorWindowBrush` | Card / Panel cấp 1 |
| `AppSurface2Brush` | `#1C2128` | `#F0F3F6` | `SystemColorWindowBrush` | Elevated Input / Hover |
| `AppSurface3Brush` | `#262C36` | `#FFFFFF` | `SystemColorWindowBrush` | Popover / Dialog |
| `AppInactiveWindowBrush` | `#12161C` | `#EEF1F4` | `SystemColorWindowBrush` | TitleBar khi mất focus |
| `AppBorderBrush` (`1px`) | `#30363D` | `#D0D7DE` | `SystemColorWindowTextBrush` | Viền phân tách sắc nét |
| `AppTextPrimaryBrush` | `#E6EDF3` | `#1F2328` | `SystemColorWindowTextBrush` | `>= 12:1` trên Canvas/Surface 1 |
| `AppTextMutedBrush` | `#8B949E` | `#59636E` | `SystemColorGrayTextBrush` | `>= 4.6:1` (Đạt WCAG AA) |
| `AppBrandAccentBrush` | `#3B82F6` | `#0969DA` | `SystemColorHighlightBrush` | Primary CTA / Focus Ring |
| `AppBrandAccentHoverBrush` | `#60A5FA` | `#0550AE` | `SystemColorHighlightBrush` | Hover state |
| `AppSuccessBrush` | `#3FB950` | `#1A7F37` | `SystemColorHighlightBrush` | Passed Lint / Active LTS |
| `AppWarningBrush` | `#D29922` | `#9A6700` | `SystemColorHighlightBrush` | Approaching EOL / Override |
| `AppDangerBrush` | `#F85149` | `#CF222E` | `SystemColorHighlightBrush` | Rule Conflict / CVE Critical |
| `AppInfoBrush` | `#58A6FF` | `#0969DA` | `SystemColorHighlightBrush` | InfoBar / Sync Status |

---

## 2. Typography & Multi-DPI (`100%–200%`)

- **UI Font:** `Segoe UI Variable` (hỗ trợ đầy đủ bộ dấu tiếng Việt sắc nét ở mọi mức DPI `100%`, `125%`, `150%`, `200%`).
- **Monospace Font:** `Cascadia Code` (dùng cho Markdown Preview, JSON Manifest, 3-Way Diff, Error Codes, `correlationId`, Token Count).
- **Tabular Numerals:** Bắt buộc bật `Typography.NumeralAlignment="Tabular"` (`tabular-nums`) cho mọi con số biến động (Token count, số lượng block, phần trăm tiến độ, thời gian compile ms, version numbers) để chống nhảy layout.
- **Thang kích thước:**
  - Page Title: `20px` SemiBold (`LineHeight 28px`)
  - Section Header: `15px` SemiBold (`LineHeight 22px`)
  - Body UI: `13px–14px` Regular (`LineHeight 20px`)
  - Caption / Metadata: `12px` Regular (`LineHeight 16px`)
  - Code / Diff: `13px` `Cascadia Code` (`LineHeight 20px`)
- **Spacing Scale:** Hệ lưới bội số `4px` (`4`, `8`, `12`, `16`, `20`, `24`). Corner radius: `8px` (Cards/Panels), `6px` (Buttons/Inputs), `4px` (Badges/Chips).

---

## 3. Window Chrome, Bố cục Bất đối xứng & Anti-Scroll Contract

- **Window Minimum Size:** `MinWidth = 1024`, `MinHeight = 680`.
- **Safe Multi-Monitor Restore:** Khi khởi động, đọc `windowBounds` từ `settings.json` và xác minh bằng `DisplayArea.GetFromRect` rằng ít nhất `200x120px` vùng TitleBar nằm trong màn hình đang kết nối; nếu màn hình phụ đã bị tháo, tự động đưa cửa sổ về trung tâm màn hình chính.
- **Custom TitleBar (cao `40px`, Mica Alt):**
  - Trái: App Icon (Fluent vector) + tên `PromptForge Studio` + tên dự án hiện tại.
  - Giữa: Nút kích hoạt **Command Palette** (`Ctrl+K`) rộng tối đa `360px`.
  - Phải: Pill chỉ báo trạng thái **Pack Sync / Tech Radar** (Offline/Synced/Update Available) + nút System Minimize/Maximize/Close chuẩn Windows 11.
- **Lưới bất đối xứng (Asymmetric Split-Pane):**
  - **Prompt Studio:** `35% / 65%` (Wizard & Constraint/Radar Alerts bên trái | Dynamic Phase Tabs, Linter Bar, Token Budget & Live Compiler bên phải), có thanh kéo `GridSplitter` (`MinLeft=320px`, `MinRight=480px`).
  - **Knowledge Hub:** `30% / 70%` (Danh sách cập nhật / Tech Radar / Staging Queue bên trái | Khung 3-Way Diff hoặc chi tiết bên phải).
- **Anti-Double-Scroll & Zero Horizontal Overflow Contract:**
  - Khung Root (`NavigationView` content) **không bao giờ** bọc thêm `ScrollViewer` ngoài cùng.
  - Mỗi pane trong Split-Pane quản lý **duy nhất 1 trục cuộn dọc nội bộ** (`VerticalScrollBarVisibility="Auto"`, `HorizontalScrollBarVisibility="Disabled"`).
  - Bắt buộc `TextWrapping="Wrap"` hoặc `TextTrimming="CharacterEllipsis"` cho mọi tiêu đề/nhãn động; **0 tràn ngang ở `1024px`**.
- **UI Virtualization:** Mọi danh sách có khả năng `> 50` phần tử (Atomic Blocks, Logic Rules, Audit Logs, Staging Items, Tech Radar) bắt buộc dùng `ListView` / `ItemsRepeater` với `ItemsStackPanel` / `StackLayout` ảo hóa, không dùng `StackPanel` bên trong `ScrollViewer`.

---

## 4. Đồng bộ Theme WinUI 3 <-> Pooled `WebView2`

- Khi người dùng đổi Theme (`Dark` / `Light` / `High Contrast`), `WebView2HostService` phát JSON message qua `PostWebMessageAsJson`:
  ```json
  {
    "type": "SET_THEME",
    "payload": {
      "mode": "dark",
      "tokens": {
        "canvas": "#0D1117",
        "surface1": "#161B22",
        "border": "#30363D",
        "textPrimary": "#E6EDF3",
        "textMuted": "#8B949E",
        "accent": "#3B82F6",
        "success": "#3FB950",
        "danger": "#F85149"
      }
    }
  }
  ```
- Trang HTML tĩnh trong `https://appassets.local` cập nhật CSS custom properties (`:root`) tức thì trong 1 frame, đảm bảo **0 nhấp nháy trắng (white flash)** khi chuyển đổi Dark/Light hoặc chuyển tab.

---

## 5. Icon, Motion, Feedback & Desktop Ergonomics

### 5.1. Icon & Motion
- **0 Emoji tuyệt đối** trong toàn bộ giao diện sản phẩm (nhãn nút, tab, badge, trạng thái, thông báo). Sử dụng **100% Fluent System Icons** (`SymbolIcon` / `FontIcon` từ `Segoe Fluent Icons`).
- **Motion:** Thời lượng `150ms–250ms`, sử dụng `Compositor` / GPU-accelerated opacity & transform. Bắt buộc kiểm tra `UISettings.AnimationsEnabled`; khi OS tắt hiệu ứng chuyển động, chuyển về `0ms` tức thì.

### 5.2. Thành phần Phản hồi (Feedback Standards)
- **Inline Validation:** Hiển thị ngay dưới trường nhập lỗi bằng `AppDangerBrush` + icon cảnh báo, liên kết với `AutomationProperties.HelpText`.
- **InfoBar / Toast:** Dùng `InfoBar` không chặn thao tác cho thông báo thành công/cảnh báo nhẹ (tự đóng sau `4s` với Success, giữ nguyên cho Error).
- **ProgressBanner có nút Hủy (`Cancel`):** Bắt buộc xuất hiện ở mọi tác vụ nền dài (Pack Sync, Live Tech Radar Scan, AI Ingestion, Local Repo Scan), nối trực tiếp tới `CancellationTokenSource.Cancel()`.
- **ConfirmDialog:** Bắt buộc cho mọi hành động phá hủy/ghi đè (Rollback Pack, Reset Override to Base, Xóa Project, Export ghi đè repo local).
- **Loading Skeleton:** Khung shimmer tối giản dùng `AppSurface2Brush` khi nạp dữ liệu, cấm dùng màn hình trắng trống.

### 5.3. Desktop Ergonomics & Phím tắt
| Phím tắt | Hành động |
| :--- | :--- |
| `Ctrl + K` | Mở **Command Palette** (nhảy nhanh tới màn hình, dự án, block, hành động) |
| `Ctrl + S` | Lưu cấu hình dự án / Lưu User Override hiện tại |
| `Ctrl + Shift + C` | Copy toàn bộ nội dung Phase đang chọn vào Clipboard |
| `Ctrl + E` | Mở luồng **Export Bridge** (`.zip` hoặc Local Repo kèm Diff) |
| `Ctrl + R` / `F5` | Biên dịch lại (Re-compile) hoặc làm mới danh sách hiện tại |
| `Ctrl + ,` | Mở màn hình **Settings & Diagnostics** |
| `Esc` | Đóng Dialog / Command Palette / Hủy chỉnh sửa inline |

- **Context Menu chuột phải:** Bắt buộc trên danh sách Block (Edit Override, Reset to Base, Copy Slug, View History), Project (Open in Studio, Scan Local Repo, Export, Delete) và Staging Queue (Inspect 3-Way Diff, Approve, Reject).
- **Single-Instance Mutex:** Ứng dụng sử dụng Named Mutex (`Global\PromptForgeStudio_SingleInstance_<UserSidHash>`) — nếu người dùng mở lần thứ 2, tự động kích hoạt (bring to foreground) cửa sổ đang chạy thay vì mở thêm tiến trình mới.
