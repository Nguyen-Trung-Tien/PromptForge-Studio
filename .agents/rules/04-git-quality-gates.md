# Rule 04 — Git Workflow, Conventional Commits & Quality Gates

## 1. Conventional Commits
Mọi commit bắt buộc tuân theo chuẩn Conventional Commits:
- `feat(scope): ...` — tính năng mới
- `fix(scope): ...` — sửa lỗi
- `docs(scope): ...` — tài liệu, ADR, `.agents/`
- `refactor(scope): ...` — tái cấu trúc không đổi hành vi
- `test(scope): ...` — bổ sung hoặc cập nhật kiểm thử
- `chore(scope): ...` — cấu hình build, nâng cấp dependency

Ví dụ: `docs(phase-0): initialize architecture specs, ADRs and agent governance`

## 2. Cổng kiểm định `verify` (Bắt buộc xanh 100% trước khi xong task/PR)
Mọi thay đổi mã nguồn phải vượt qua cổng kiểm định chuẩn trên PowerShell Windows:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1
```

Script `scripts/verify.ps1` thực thi đầy đủ chuỗi kiểm định:
1. `dotnet build build/PromptForgeStudio.slnx --configuration Release --no-incremental` (với `TreatWarningsAsErrors=true` & `NuGetAudit`)
2. `dotnet list build/PromptForgeStudio.slnx package --vulnerable --include-transitive` (Supply Chain Gate)
3. `scripts/check-i18n.ps1` (khớp 1-1 `vi-VN` <-> `en-US` <-> `ErrorCodes`)
4. `scripts/check-xaml-tokens.ps1` (0 hardcoded HEX, 0 Emoji)
5. `dotnet test build/PromptForgeStudio.slnx --configuration Release --no-build` (Unit, Integration, `NetArchTest`, và **Seeded End-to-End Compile Test** đảm bảo 0 `LINT_UNRESOLVED_VAR`)

## 3. Quy tắc dừng & báo cáo
- Nếu bất kỳ bước nào trong cổng `verify` thất bại, **cấm bỏ qua hoặc nới lỏng rule** (như tắt `TreatWarningsAsErrors` hay `NuGetAudit`); phải khắc phục tận gốc và chạy lại toàn bộ cổng `verify`.
- Mọi thay đổi kiến trúc quan trọng phải cập nhật đồng bộ tài liệu trong `docs/` hoặc tạo ADR mới trong `docs/adr/`.
