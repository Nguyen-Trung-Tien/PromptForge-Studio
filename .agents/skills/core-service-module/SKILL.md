---
name: core-service-module
description: Xây dựng Core Service, Hexagonal Port, DAG Rule Engine, Compiler hoặc Linter trong PromptForge.Domain & PromptForge.Application tuân thủ Result<T, AppError>, CancellationToken và Zero UI Dependency.
---

# Skill: `core-service-module`

## Khi nào sử dụng
Khi thêm hoặc mở rộng bất kỳ Use Case, Domain Service, Port Interface hay Adapter nào trong `PromptForge.Domain`, `PromptForge.Application` hoặc `PromptForge.Infrastructure`.

## Quy trình bắt buộc
1. **Kiểm tra biên giới lớp:** Đọc `references/layer-boundaries.md` — `PromptForge.Domain` có 0 external dependency.
2. **Định nghĩa Contract trước:** Khai báo Port trong `PromptForge.Application/Ports/` nhận `CancellationToken ct` và trả về `Task<Result<T, AppError>>`.
3. **Không chuỗi lỗi cứng:** Mọi nhánh thất bại bắt buộc trả mã từ `ErrorCodes` (xem `docs/04-ipc-api-contract-errors.md`) kèm `correlationId`.
4. **Async Hygiene:** Dùng `.ConfigureAwait(false)` ở mọi lời gọi `await`; cấm `.Result`/`.Wait()`.
5. **Kiểm thử bắt buộc:** Viết Unit Tests bao phủ cả happy path, fail-fast conflict/cycle, cancellation và boundary `NetArchTest`.

## Tài nguyên đi kèm
- `references/layer-boundaries.md` — Quy tắc ranh giới 5-project Clean/Hexagonal.
- `scripts/verify-core-layer.ps1` — Script kiểm tra nhanh không có import cấm trong `PromptForge.Domain`.
- `examples/sample-service-contract.md` — Mẫu chuẩn Interface Port + `Result<T, AppError>`.
- `resources/service-checklist.md` — Checklist nghiệm thu trước khi commit.
