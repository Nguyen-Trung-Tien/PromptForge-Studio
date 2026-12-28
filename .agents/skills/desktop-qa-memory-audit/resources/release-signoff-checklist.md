# Release Sign-Off Checklist
- [ ] `dotnet build` Release 0 warnings / 0 errors (`TreatWarningsAsErrors=true`)
- [ ] `dotnet list package --vulnerable --include-transitive` trả 0 lỗ hổng
- [ ] `check-i18n.ps1` và `check-xaml-hardcoded-hex.ps1` xanh 100%
- [ ] Cold Start `< 1.5s`, Compile `< 50ms`, RAM `< 250MB`
- [ ] Multi-DPI `100% / 125% / 150% / 200%` tại `1024x680` không tràn ngang, không double-scroll
- [ ] 100% Offline mode hoạt động cho toàn bộ tính năng lõi
- [ ] `audit-diagnostic-bundle.ps1` xác nhận 0 rò rỉ secret
- [ ] Gói Velopack cài đặt & cập nhật delta thành công dưới quyền `STANDARD_USER`
