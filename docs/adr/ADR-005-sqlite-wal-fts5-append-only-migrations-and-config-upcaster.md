# ADR-005: SQLite WAL + FTS5, Append-Only Migrations, Backup Retention & Config Upcaster

- **Trạng thái:** `ACCEPTED`
- **Ngày chốt:** `2026-12-28`

## 1. Bối cảnh (Context)
PromptForge Studio lưu trữ dữ liệu có quan hệ chặt (10 bảng: Knowledge Packs, History, Atomic Blocks, User Overrides, Logic Rules, Tech Radar, Staging, Projects, Compiled Runs, Audit Logs) cần tìm kiếm toàn văn tức thì trên 1.000+ blocks và phải sống sót an toàn qua nhiều năm nâng cấp phiên bản mà không làm hỏng dữ liệu dự án cũ của người dùng.

## 2. Quyết định (Decision)
1. **SQLite WAL + FTS5 (`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3`):**
   - Dùng `SQLitePCLRaw.bundle_e_sqlite3` để đảm bảo bản build SQLite nhúng luôn bật sẵn **FTS5** trên mọi máy Windows.
   - Bật cứng PRAGMAs: `journal_mode=WAL`, `synchronous=NORMAL`, `foreign_keys=ON`, `busy_timeout=5000`, `temp_store=MEMORY`.
   - Lập chỉ mục toàn văn `prompt_blocks_fts` bằng `unicode61 remove_diacritics 0` (giữ chính xác dấu tiếng Việt khi tìm kiếm) và đồng bộ tự động qua SQLite Triggers.
2. **Append-Only Migrations & Idempotent Seed:**
   - Thư mục `database/migrations/` là **Tier 2 (Create-Only)** — cấm tuyệt đối sửa/xóa file migration cũ.
   - Mỗi migration ghi checksum SHA-256 vào `__schema_migrations`; nếu phát hiện migration cũ bị sửa đổi -> dừng khởi động và báo `DB_MIGRATION_FAILED`.
   - Seed dữ liệu mặc định (Web Fullstack + Desktop Native) viết theo kiểu **Idempotent** (`INSERT OR IGNORE`).
3. **`BackupRetentionManager` (Tối đa 5 bản):**
   - Tự động gọi SQLite Online Backup API (`BackupDatabase`) tạo bản sao `.db` trước mọi lần Migration, Pack Sync hoặc Rollback vào `%LOCALAPPDATA%\PromptForgeStudio\backups\`.
   - Giữ tối đa **5 bản gần nhất** và xóa bản cũ nhất vượt ngưỡng để chống phình dung lượng ổ đĩa.
4. **ProjectConfig Upcaster Pipeline (`v1 -> v2 -> vN`):**
   - Mọi bản ghi `projects` lưu kèm `config_schema_version` và cột `version` (Optimistic Locking).
   - Khi mở dự án có `config_schema_version < CurrentSchemaVersion`, dữ liệu đi qua chuỗi `IConfigUpcasterStep` thuần (pure JSON transform) tuần tự từng bậc `v1->v2->...->vN`. Nếu hỏng cấu trúc trả `CONFIG_UPCAST_FAILED` mà không ghi đè dữ liệu gốc.
5. **Local `settings.json` Resilient Recovery:** Gắn `schemaVersion`; nếu file JSON bị lỗi cú pháp khi đọc, đổi tên sang `.corrupt.<timestamp>` và khôi phục mặc định an toàn.

## 3. Hệ quả (Consequences)
- **Tích cực:** Tìm kiếm FTS5 `< 30ms`, bảo đảm toàn vẹn dữ liệu kể cả khi mất điện đột ngột, nâng cấp schema mượt mà không vỡ dự án cũ và kiểm soát chặt dung lượng backup.
- **Trade-off:** Mỗi khi thay đổi cấu trúc `ProjectConfig` ở các phiên bản sau, lập trình viên bắt buộc viết thêm 1 `IConfigUpcasterStep` kèm unit test tương ứng.
