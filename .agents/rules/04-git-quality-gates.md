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
Từ Phase 1 trở đi, mọi thay đổi mã nguồn phải vượt qua chuỗi kiểm định sau (trên PowerShell Windows):

```powershell
# 1. Build Release/Debug với TreatWarningsAsErrors=true & NuGetAudit
dotnet build PromptForge.sln --configuration Release --no-incremental; if ($LASTEXITCODE -ne 0) { exit 1 }

# 2. Quét lỗ hổng phụ thuộc trực tiếp & bắc cầu (Supply Chain Gate)
dotnet list PromptForge.sln package --vulnerable --include-transitive; if ($LASTEXITCODE -ne 0) { exit 1 }

# 3. Kiểm tra đồng bộ khóa i18n (vi-VN <-> en-US <-> ErrorCodes)
powershell -NoProfile -ExecutionPolicy Bypass -File .agents/skills/i18n-sync/scripts/check-i18n.ps1; if ($LASTEXITCODE -ne 0) { exit 1 }

# 4. Chạy toàn bộ Unit, Integration & NetArchTest
dotnet test PromptForge.sln --configuration Release --no-build; if ($LASTEXITCODE -ne 0) { exit 1 }
```

## 3. Quy tắc dừng & báo cáo
- Nếu bất kỳ bước nào trong cổng `verify` thất bại, **cấm bỏ qua hoặc nới lỏng rule** (như tắt `TreatWarningsAsErrors` hay `NuGetAudit`); phải khắc phục tận gốc và chạy lại toàn bộ cổng `verify`.
- Mọi thay đổi kiến trúc quan trọng phải cập nhật đồng bộ tài liệu trong `docs/` hoặc tạo ADR mới trong `docs/adr/`.
