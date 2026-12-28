-- Migration 0001: Initial PromptForge Studio Schema (10 Core Tables + FTS5 + 6 Sync Triggers)
-- Tier 2 Create-Only: NEVER modify or delete after release.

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

-- 2. pack_history (Snapshot for 1-click Rollback)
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

-- 3. prompt_blocks (Base Layer from Knowledge Pack)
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

-- 3b. Virtual FTS5 table for full-text search (< 30ms, preserving Vietnamese diacritics)
CREATE VIRTUAL TABLE IF NOT EXISTS prompt_blocks_fts USING fts5(
    block_id UNINDEXED,
    slug,
    title,
    category,
    content_md,
    tokenize = 'unicode61 remove_diacritics 0'
);

-- 4. user_block_overrides (User Override Layer strictly separated from Base Layer)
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

-- 6. tech_radar_items (Tier 2 Knowledge Update)
CREATE TABLE IF NOT EXISTS tech_radar_items (
    stack_key           TEXT PRIMARY KEY,
    current_lts         TEXT NOT NULL,
    eol_date            TEXT NULL,
    cve_severity        TEXT NOT NULL DEFAULT 'NONE' CHECK (cve_severity IN ('NONE', 'LOW', 'MODERATE', 'HIGH', 'CRITICAL')),
    recommended_version TEXT NOT NULL,
    source_url          TEXT NOT NULL,
    checked_at          TEXT NOT NULL
);

-- 7. knowledge_staging (Human-in-the-loop Review Queue)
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

-- 8. projects (Optimistic Locking via version column)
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

-- 10. audit_logs (Append-Only)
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

-- FTS5 Sync Triggers (Base Layer & User Override Layer)
CREATE TRIGGER IF NOT EXISTS trg_prompt_blocks_fts_insert
AFTER INSERT ON prompt_blocks
BEGIN
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    VALUES (NEW.id, NEW.slug, NEW.title, NEW.category, NEW.content_md);
END;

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

CREATE TRIGGER IF NOT EXISTS trg_prompt_blocks_fts_delete
AFTER DELETE ON prompt_blocks
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = OLD.id;
END;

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

CREATE TRIGGER IF NOT EXISTS trg_user_overrides_fts_delete
AFTER DELETE ON user_block_overrides
BEGIN
    DELETE FROM prompt_blocks_fts WHERE block_id = OLD.block_id;
    INSERT INTO prompt_blocks_fts(block_id, slug, title, category, content_md)
    SELECT id, slug, title, category, content_md
    FROM prompt_blocks WHERE id = OLD.block_id;
END;
