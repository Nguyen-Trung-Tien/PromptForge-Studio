---
name: desktop-ui-feature
description: Xây dựng Page, UserControl hoặc Dialog WinUI 3 tuân thủ Semantic ResourceDictionary Tokens, Mica Alt, Anti-Double-Scroll, UI Virtualization, 5 Trạng thái UI, 0 Emoji và phím tắt Desktop.
---

# Skill: `desktop-ui-feature`

## Khi nào sử dụng
Khi thiết kế hoặc triển khai bất kỳ màn hình, thành phần giao diện hoặc hộp thoại nào trong `PromptForge.App`.

## Quy trình bắt buộc
1. **Semantic Tokens Only:** Cấm hardcode mã màu HEX trong Page/UserControl — 100% dùng `ThemeResource` từ `Themes/SemanticTokens.xaml`.
2. **Mica Alt & Solid Elevation:** Chỉ TitleBar & Sidebar dùng Mica Alt; vùng làm việc dùng Solid Elevation (`AppCanvasBrush` / `AppSurface1Brush`).
3. **5 Trạng thái UI & Dirty Guard:** Bắt buộc đủ Loading Skeleton, Empty + CTA, Filtered Empty + Reset, Error (`error.code` + Copy `correlationId` + Retry), Populated + `ProgressBanner` có nút Hủy.
4. **0 Emoji & Anti-Scroll:** 100% `Segoe Fluent Icons`; 0 double-scroll; 0 tràn ngang ở `1024x680`; Virtualization cho danh sách `> 50` mục; `tabular-nums` cho mọi số liệu.
5. **Pooled `WebView2`:** Mượn instance duy nhất qua `WebView2HostService` (`WebView2Lease`), cấm `new WebView2()`.
6. **Cleanup:** Hủy đăng ký toàn bộ `EventHandler` trong `Unloaded`.

## Tài nguyên đi kèm
- `references/winui3-anti-slop-checklist.md`
- `scripts/check-xaml-hardcoded-hex.ps1`
- `examples/semantic-page-skeleton.md`
- `resources/keyboard-shortcuts.json`
