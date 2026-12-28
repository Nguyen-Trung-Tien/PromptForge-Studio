# Core Service Checklist
- [ ] Interface nằm trong `PromptForge.Application/Ports/`
- [ ] Mọi phương thức async nhận `CancellationToken` và dùng `.ConfigureAwait(false)`
- [ ] Không trả chuỗi lỗi văn bản cứng cho user (chỉ dùng `ErrorCodes`)
- [ ] Ghi SQLite đi qua `ISqliteWriteQueue`
- [ ] Đã có Unit Test cho cả lỗi fail-fast và cancellation
