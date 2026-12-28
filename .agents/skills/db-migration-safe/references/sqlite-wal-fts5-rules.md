# SQLite WAL, FTS5 & Append-Only Migration Rules
- Bắt buộc PRAGMAs: `journal_mode=WAL`, `synchronous=NORMAL`, `foreign_keys=ON`, `busy_timeout=5000`, `temp_store=MEMORY`.
- Ghi DB tuần tự qua `ISqliteWriteQueue` (`Channel<T>`).
- `BackupRetentionManager` giữ tối đa 5 bản sao lưu `.db` trong `%LOCALAPPDATA%\PromptForgeStudio\backups\`.
- Cấm chỉnh sửa file trong `database/migrations/` đã commit (kiểm tra checksum qua `__schema_migrations`).
