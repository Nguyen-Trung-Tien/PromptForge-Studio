---
name: desktop-qa-memory-audit
description: Kiểm định hiệu năng, bộ nhớ (< 250MB), Handle/WebView2 Leak, Cold Start (< 1.5s), Multi-DPI (100%-200%), WCAG 2.1 AA và Diagnostic Bundle Scrubbing trước mỗi mốc phát hành.
---

# Skill: `desktop-qa-memory-audit`

## Khi nào sử dụng
Trước khi chốt mỗi Batch của Phase 4 và trước khi phát hành bản Velopack Release.

## Quy trình bắt buộc
1. **Đo KPI Hiệu năng:** Cold Start `< 1.5s`, Compile + Lint + Tokenize `< 50ms`, FTS5 Search `< 30ms`.
2. **Kiểm toán Memory & Handle Leak:** Mở/đóng 50 chu kỳ chuyển giữa 5 màn hình + mở/đóng `ExportDiffConfirmDialog` và `ThreeWayMergeDialog` -> xác nhận chỉ có **1 Pooled `WebView2`** và Working Set ổn định `< 250MB`.
3. **Kiểm tra Multi-DPI & Anti-Scroll:** Kiểm thử tại `1024x680` trên DPI `100%`, `125%`, `150%`, `200%` -> 0 double-scroll, 0 tràn ngang, 0 vỡ dấu tiếng Việt.
4. **Kiểm tra Bảo mật & Scrubbing:** Xuất `Diagnostic Bundle (.zip)` và chạy regex scan xác nhận 0 API key, token, hay username bị rò rỉ.
5. **Chạy cổng `verify`:** Build + `NuGetAudit` (`dotnet list package --vulnerable --include-transitive`) + `i18n:check` + Test.

## Tài nguyên đi kèm
- `references/qa-slo-matrix.md`
- `scripts/audit-diagnostic-bundle.ps1`
- `examples/sample-qa-audit-report.md`
- `resources/release-signoff-checklist.md`
