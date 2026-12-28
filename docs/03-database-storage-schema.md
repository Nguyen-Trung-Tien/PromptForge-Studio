# 03 — Database & Local Storage Schema Specification

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Engine:** SQLite WAL + FTS5 (`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3`)

---

## 1. Mermaid Entity-Relationship Diagram (10 Bảng lõi + 1 Bảng ảo FTS5)

```mermaid
erDiagram
    knowledge_packs ||--o{ pack_history : "snapshots"
    knowledge_packs ||--o{ prompt_blocks : "contains"
    knowledge_packs ||--o{ logic_rules : "defines"
    prompt_blocks ||--o| user_block_overrides : "overridden_by"
    prompt_blocks ||--|| prompt_blocks_fts : "indexed_by_fts5"
    prompt_blocks ||--o{ logic_rules : "targeted_by"
    projects ||--o{ compiled_runs : "produces"

    knowledge_packs {
        TEXT id PK
        TEXT name
        TEXT source_url
        TEXT pack_version
        TEXT manifest_version
        TEXT min_app_version
        TEXT manifest_hash
        TEXT manifest_json
        INTEGER is_active
        TEXT synced_at
    }

    pack_history {
        TEXT id PK
        TEXT pack_id FK
        TEXT pack_version
        TEXT manifest_hash
        TEXT snapshot_json
        TEXT archived_at
    }

    prompt_blocks {
        TEXT id PK
        TEXT pack_id FK
        TEXT slug
        TEXT phase_key
        TEXT platform_key
        TEXT category
        TEXT title
        TEXT content_md
        TEXT content_hash
        INTEGER version
        INTEGER is_active
        TEXT updated_at
    }

    prompt_blocks_fts {
        TEXT block_id
        TEXT slug
        TEXT title
        TEXT category
        TEXT content_md
    }

    user_block_overrides {
        TEXT block_id PK_FK
        INTEGER base_version
        TEXT base_hash
        TEXT override_content_md
        TEXT updated_at
    }

    logic_rules {
        TEXT id PK
        TEXT pack_id FK
        INTEGER priority
        TEXT if_expr_json
        TEXT action_type
        TEXT target_block_id FK
        TEXT depends_on_block_id
        TEXT error_code
        INTEGER is_active
    }

    tech_radar_items {
        TEXT stack_key PK
        TEXT current_lts
        TEXT eol_date
        TEXT cve_severity
        TEXT recommended_version
        TEXT source_url
        TEXT checked_at
    }

    knowledge_staging {
        TEXT id PK
        TEXT source_type
        TEXT target_entity
        TEXT target_id
        TEXT diff_payload_json
        TEXT status
        TEXT review_note
        TEXT created_at
        TEXT resolved_at
    }

    projects {
        TEXT id PK
        TEXT name
        TEXT local_repo_path
        INTEGER config_schema_version
        TEXT config_json
        INTEGER version
        TEXT created_at
        TEXT updated_at
    }

    compiled_runs {
        TEXT id PK
        TEXT project_id FK
        TEXT pack_version
        TEXT phases_snapshot_json
        TEXT lint_report_json
        TEXT phase_checklist_json
        TEXT created_at
    }

    audit_logs {
        INTEGER id PK
        TEXT correlation_id
        TEXT action
        TEXT entity_type
        TEXT entity_id
        TEXT metadata_json
        TEXT created_at
    }
```

---

## 2. Đặc tả DDL chi tiết (SQLite 3 + FTS5)

```sql
-- 1. knowledge_packs
CREATE TABLE IF NOT EXISTS knowledge_packs (
    id                TEXT PRIMARY KEY,
    name              TEXT NOT NULL,
    source_url        TEXT NOT NULL,
    pack_version      TEXT NOT NULL,
    manifest_version  TEXT NOT NULL,
    min_app_version   TEXT NOT NULL,
    manifest_hash     TEXT NOT NULL,
    manifest_json     TEXT NOT NULL,
    is_active         INTEGER NOT NULL DEFAULT 0 CHECK (is_active IN (0, 1)),
    synced_at         TEXT NOT NULL
);

-- 2. pack_history (Snapshot để Rollback 1 chạm)
CREATE TABLE IF NOT EXISTS pack_history (
    id                TEXT PRIMARY KEY,
    pack_id           TEXT NOT NULL REFERENCES knowledge_packs(id) ON DELETE CASCADE,
    pack_version      TEXT NOT NULL,
    manifest_hash     TEXT NOT NULL,
    snapshot_json     TEXT NOT NULL,
    archived_at       TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_pack_history_pack_archived
    ON pack_history(pack_id, archived_at DESC);

-- 3. prompt_blocks (Base Layer từ Knowledge Pack)
CREATE TABLE IF NOT EXISTS prompt_blocks (
    id                TEXT PRIMARY KEY,
    pack_id           TEXT NOT NULL REFERENCES knowledge_packs(id) ON DELETE CASCADE,
    slug              TEXT NOT NULL,
    phase_key         TEXT NOT NULL,
    platform_key      TEXT NOT NULL,
    category          TEXT NOT NULL,
    title             TEXT NOT NULL,
    content_md        TEXT NOT NULL,
    content_hash      TEXT NOT NULL,
    version           INTEGER NOT NULL DEFAULT 1,
    is_active         INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0, 1)),
    updated_at        TEXT NOT NULL,
    UNIQUE(pack_id, slug)
);
CREATE INDEX IF NOT EXISTS idx_prompt_blocks_lookup
    ON prompt_blocks(pack_id, platform_key, phase_key, is_active);

-- 3b. Bảng ảo FTS5 (Tìm kiếm toàn văn tức thì < 30ms)
CREATE VIRTUAL TABLE IF NOT EXISTS prompt_blocks_fts USING fts5(
    block_id UNINDEXED,
    slug,
    title,
    category,
    content_md,
    tokenize = 'unicode61 remove_diacritics 0'
);

-- 4. user_block_overrides (User Override Layer tách biệt tuyệt đối)
CREATE TABLE IF NOT EXISTS user_block_overrides (
    block_id            TEXT PRIMARY KEY REFERENCES prompt_blocks(id) ON DELETE CASCADE,
    base_version        INTEGER NOT NULL,
    base_hash           TEXT NOT NULL,
    override_content_md TEXT NOT NULL,
    updated_at          TEXT NOT NULL
);

-- 5. logic_rules (DAG Rule Engine)
CREATE TABLE IF NOT EXISTS logic_rules (
    id                  TEXT PRIMARY KEY,
    pack_id             TEXT NOT NULL REFERENCES knowledge_packs(id) ON DELETE CASCADE,
    priority            INTEGER NOT NULL DEFAULT 100,
    if_expr_json        TEXT NOT NULL,
    action_type         TEXT NOT NULL CHECK (action_type IN ('REQUIRE', 'EXCLUDE', 'WARN')),
    target_block_id     TEXT NOT NULL REFERENCES prompt_blocks(id) ON DELETE CASCADE,
    depends_on_block_id TEXT NULL REFERENCES prompt_blocks(id) ON DELETE SET NULL,
    error_code          TEXT NULL,
    is_active           INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0, 1))
);
CREATE INDEX IF NOT EXISTS idx_logic_rules_pack_priority
    ON logic_rules(pack_id, is_active, priority DESC);

-- 6. tech_radar_items (Tầng cập nhật 2)
CREATE TABLE IF NOT EXISTS tech_radar_items (
    stack_key           TEXT PRIMARY KEY,
    current_lts         TEXT NOT NULL,
    eol_date            TEXT NULL,
    cve_severity        TEXT NOT NULL DEFAULT 'NONE' CHECK (cve_severity IN ('NONE', 'LOW', 'MODERATE', 'HIGH', 'CRITICAL')),
    recommended_version TEXT NOT NULL,
    source_url          TEXT NOT NULL,
    checked_at          TEXT NOT NULL
);

-- 7. knowledge_staging (Hàng chờ duyệt 3-Way Diff / AI Ingestion / Radar)
CREATE TABLE IF NOT EXISTS knowledge_staging (
    id                  TEXT PRIMARY KEY,
    source_type         TEXT NOT NULL CHECK (source_type IN ('PACK_SYNC', 'AI_INGEST', 'TECH_RADAR')),
    target_entity       TEXT NOT NULL CHECK (target_entity IN ('PROMPT_BLOCK', 'LOGIC_RULE', 'TECH_RADAR_ITEM')),
    target_id           TEXT NULL,
    diff_payload_json   TEXT NOT NULL,
    status              TEXT NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED', 'MERGED')),
    review_note         TEXT NULL,
    created_at          TEXT NOT NULL,
    resolved_at         TEXT NULL
);
CREATE INDEX IF NOT EXISTS idx_knowledge_staging_status
    ON knowledge_staging(status, created_at DESC);

-- 8. projects (Optimistic Locking qua cột version)
CREATE TABLE IF NOT EXISTS projects (
    id                    TEXT PRIMARY KEY,
    name                  TEXT NOT NULL,
    local_repo_path       TEXT NULL,
    config_schema_version INTEGER NOT NULL DEFAULT 1,
    config_json           TEXT NOT NULL,
    version               INTEGER NOT NULL DEFAULT 1,
    created_at            TEXT NOT NULL,
    updated_at            TEXT NOT NULL
);

-- 9. compiled_runs (Snapshots + Linter + DoD Checklist)
CREATE TABLE IF NOT EXISTS compiled_runs (
    id                   TEXT PRIMARY KEY,
    project_id           TEXT NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
    pack_version         TEXT NOT NULL,
    phases_snapshot_json TEXT NOT NULL,
    lint_report_json     TEXT NOT NULL,
    phase_checklist_json TEXT NOT NULL,
    created_at           TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_compiled_runs_project
    ON compiled_runs(project_id, created_at DESC);

-- 10. audit_logs (Append-Only — cấm UPDATE/DELETE ở tầng Application)
CREATE TABLE IF NOT EXISTS audit_logs (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    correlation_id  TEXT NOT NULL,
    action          TEXT NOT NULL,
    entity_type     TEXT NOT NULL,
    entity_id       TEXT NULL,
    metadata_json   TEXT NOT NULL,
    created_at      TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_audit_logs_created
    ON audit_logs(created_at DESC);
```

### 2.1. SQLite FTS5 Sync Triggers (Đồng bộ Base Layer & User Override Layer)

```sql
-- Đồng bộ khi thêm mới Base Block
CREATE TRIGGER IF NOT EXISTS trg_prompt_blocks_fts_insert
AFTER INSERT ON prompt_blocks
BEGIN
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    VALUES (NEW.id, NEW.slug, NEW.title, NEW.category, NEW.content_md);
END;

-- Đồng bộ khi cập nhật Base Block (ưu tiên override nếu đang tồn tại)
CREATE TRIGGER IF NOT EXISTS trg_prompt_blocks_fts_update
AFTER UPDATE ON prompt_blocks
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = OLD.id;
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    VALUES (
        NEW.id,
        NEW.slug,
        NEW.title,
        NEW.category,
        COALESCE((SELECT override_content_md FROM user_block_overrides WHERE block_id = NEW.id), NEW.content_md)
    );
END;

-- Đồng bộ khi xóa Base Block
CREATE TRIGGER IF NOT EXISTS trg_prompt_blocks_fts_delete
AFTER DELETE ON prompt_blocks
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = OLD.id;
END;

-- Đồng bộ khi tạo/cập nhật User Override
CREATE TRIGGER IF NOT EXISTS trg_user_overrides_fts_insert
AFTER INSERT ON user_block_overrides
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = NEW.block_id;
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    SELECT id, slug, title, category, NEW.override_content_md
    FROM prompt_blocks WHERE id = NEW.block_id;
END;

CREATE TRIGGER IF NOT EXISTS trg_user_overrides_fts_update
AFTER UPDATE ON user_block_overrides
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = NEW.block_id;
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    SELECT id, slug, title, category, NEW.override_content_md
    FROM prompt_blocks WHERE id = NEW.block_id;
END;

-- Đồng bộ khi Reset to Base (xóa User Override)
CREATE TRIGGER IF NOT EXISTS trg_user_overrides_fts_delete
AFTER DELETE ON user_block_overrides
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = OLD.block_id;
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    SELECT id, slug, title, category, content_md
    FROM prompt_blocks WHERE id = OLD.block_id;
END;
```

---

## 3. Cấu hình SQLite chuẩn Production & Single-Writer Queue

### 3.1. PRAGMA Bắt buộc khi mở mọi Connection
```sql
PRAGMA journal_mode = WAL;
PRAGMA synchronous = NORMAL;
PRAGMA foreign_keys = ON;
PRAGMA busy_timeout = 5000;
PRAGMA temp_store = MEMORY;
```

### 3.2. Single-Writer Queue (`Channel<WriteCommand>`)
- **Vấn đề:** Khi Live Tech Radar, Knowledge Pack Sync và người dùng trên UI cùng ghi vào SQLite, lỗi `SQLITE_BUSY` có thể xảy ra dù đã bật WAL.
- **Giải pháp khóa cứng:**
  - Mọi thao tác **GHI (`INSERT`/`UPDATE`/`DELETE`)** bắt buộc đi qua `ISqliteWriteQueue` dùng `System.Threading.Channels.Channel.CreateUnbounded<Func<SqliteConnection, CancellationToken, Task>>` được tiêu thụ bởi **duy nhất 1 background writer loop**.
  - Mọi thao tác **ĐỌC (`SELECT`)** chạy song song trên các connection read-only WAL snapshot mà không chặn nhau và không chặn UI Thread.
  - Khi đóng ứng dụng (`App.Exit`), writer queue drain nốt các lệnh đang xếp hàng và gọi `PRAGMA wal_checkpoint(TRUNCATE);` trước khi thoát.

---

## 4. `BackupRetentionManager`, Migration & Seed

### 4.1. Chiến lược Sao lưu (`BackupRetentionManager`)
- Tự động kích hoạt trước khi chạy **DB Migration**, **Knowledge Pack Sync**, hoặc **Pack Rollback**.
- Sử dụng SQLite Online Backup API (`SqliteConnection.BackupDatabase`) để chụp bản sao nhất quán ngay cả khi đang ở chế độ WAL vào `%LOCALAPPDATA%\PromptForgeStudio\backups\promptforge_YYYYMMDD_HHmmss_<reason>.db`.
- **Chính sách xoay vòng:** Chỉ giữ tối đa **5 bản backup gần nhất**; tự động xóa bản cũ nhất vượt ngưỡng để tránh phình dung lượng ổ đĩa.

### 4.2. Migration (Append-Only) & Idempotent Seed
- Thư mục `database/migrations/` áp dụng quy tắc **Tier 2 (Create-Only)**: chỉ thêm file mới `0001_initial_schema.sql`, `0002_...sql`; **cấm tuyệt đối sửa hoặc xóa migration đã phát hành**.
- Lưu lịch sử migration trong bảng nội bộ `__schema_migrations(version INTEGER PRIMARY KEY, checksum TEXT NOT NULL, applied_at TEXT NOT NULL)`.
- **Idempotent Seed:** Khi khởi chạy lần đầu (hoặc DB rỗng), nạp sẵn 1 Knowledge Pack mặc định (`promptforge-builtin-core`) chứa Atomic Blocks & Logic Rules chuẩn cho **Web Fullstack** và **Desktop Native** bằng `INSERT OR IGNORE` / kiểm tra `pack_id` để chạy lại nhiều lần không sinh trùng dữ liệu.

---

## 5. File cấu hình cục bộ (`settings.json`)

- Đường dẫn: `%LOCALAPPDATA%\PromptForgeStudio\settings.json`.
- **Bắt buộc có `schemaVersion`** (ví dụ `"schemaVersion": 1`). Chứa: `themeMode` (`Dark`/`Light`/`System`), `language` (`vi`/`en`), `windowBounds` (`x, y, width, height, isMaximized`), `activePackRegistryUrl`, `llmProviderConfig` (chỉ tên provider/endpoint/model — **không chứa API key**), `techRadarIntervalHours`.
- **Cơ chế tự phục hồi:** Nếu file JSON bị hỏng (corrupt/truncated), ứng dụng sao lưu file hỏng sang `settings.json.corrupt.<timestamp>`, khởi tạo lại `settings.json` mặc định an toàn và hiển thị InfoBar thông báo nhẹ cho người dùng.
