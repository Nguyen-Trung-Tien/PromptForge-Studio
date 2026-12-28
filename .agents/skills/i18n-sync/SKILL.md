---
name: i18n-sync
description: Đồng bộ 1-1 khóa tài nguyên .resw giữa tiếng Việt (vi-VN, mặc định) và tiếng Anh (en-US), đồng thời kiểm tra khớp tuyệt đối mọi ERROR_CODES.
---

# Skill: `i18n-sync`

## Khi nào sử dụng
Khi thêm nhãn UI mới, thông báo mới, hoặc bổ sung mã lỗi mới vào `ErrorCodes`.

## Quy trình bắt buộc
1. **Không hardcode text ở Core:** Mọi lỗi từ `PromptForge.Application` / `Infrastructure` chỉ trả `ErrorCodes.*` -> ánh xạ 1-1 sang khóa `Error_<CODE>` trong `Strings/vi-VN/Resources.resw` và `Strings/en-US/Resources.resw`.
2. **Đồng bộ hai chiều:** Mọi khóa thêm vào `vi-VN` bắt buộc có bản dịch chuẩn tương ứng ở `en-US` (0 khóa mồ côi, 0 chuỗi rỗng).
3. **Không Emoji:** Chuỗi trong `.resw` tuyệt đối không chứa Emoji.
4. **Chạy cổng `i18n:check`:** Thực thi `scripts/check-i18n.ps1` trước khi hoàn thành task.

## Tài nguyên đi kèm
- `references/i18n-key-conventions.md`
- `scripts/check-i18n.ps1`
- `examples/sample-error-resw.xml`
- `resources/required-error-keys.txt`
