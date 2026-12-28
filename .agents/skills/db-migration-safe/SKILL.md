---
name: db-migration-safe
description: Tạo migration SQLite append-only an toàn (Tier 2 Create-Only), đồng bộ FTS5 triggers, PRAGMA WAL và kích hoạt BackupRetentionManager tối đa 5 bản.
---

# Skill: `db-migration-safe`

## Khi nào sử dụng
Khi cần thay đổi cấu trúc bảng, index hoặc trigger SQLite trong `database/migrations/`.

## Quy trình bắt buộc
1. **Tuân thủ Tier 2 (Create-Only):** CHỈ tạo file mới đánh số tăng dần (`0002_<slug>.sql`). **Cấm tuyệt đối sửa hoặc xóa** bất kỳ file migration cũ nào.
2. **Auto-Backup trước Migration:** Mọi lệnh chạy migration trong Infrastructure phải gọi `IBackupRetentionManager.CreateBackupAsync("pre-migration", ct)` trước khi mở transaction nâng cấp.
3. **Đồng bộ FTS5 & Foreign Keys:** Giữ nguyên `PRAGMA foreign_keys=ON;` và cập nhật đồng bộ triggers cho `prompt_blocks_fts` nếu thay đổi cột nội dung/tiêu đề.
4. **Idempotent Seed & Upcaster:** Nếu thay đổi cấu trúc `projects.config_json`, bắt buộc viết kèm `IConfigUpcasterStep` (`vN -> vN+1`).

## Tài nguyên đi kèm
- `references/sqlite-wal-fts5-rules.md`
- `scripts/verify-migrations-append-only.ps1`
- `examples/0002_sample_migration.sql`
- `resources/migration-template.sql`
