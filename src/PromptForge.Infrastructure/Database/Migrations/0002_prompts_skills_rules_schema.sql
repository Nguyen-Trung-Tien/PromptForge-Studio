-- Migration 0002: Prompts, Skills (Folder Packages), Agent Rules & Antigravity Workspaces Schema
-- Tier 2 Create-Only: NEVER modify or delete after release.

-- 1. prompts (Reusable Prompt Library)
CREATE TABLE IF NOT EXISTS prompts (
    id          TEXT PRIMARY KEY,
    slug        TEXT NOT NULL UNIQUE,
    title       TEXT NOT NULL,
    category    TEXT NOT NULL DEFAULT 'General',
    tags_json   TEXT NOT NULL DEFAULT '[]',
    description TEXT NOT NULL DEFAULT '',
    content_md  TEXT NOT NULL,
    is_favorite INTEGER NOT NULL DEFAULT 0 CHECK (is_favorite IN (0, 1)),
    version     INTEGER NOT NULL DEFAULT 1,
    created_at  TEXT NOT NULL,
    updated_at  TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_prompts_category_updated
    ON prompts(category, updated_at DESC);

CREATE VIRTUAL TABLE IF NOT EXISTS prompts_fts USING fts5(
    prompt_id UNINDEXED,
    slug,
    title,
    category,
    tags_text,
    description,
    content_md,
    tokenize = 'unicode61 remove_diacritics 0'
);

CREATE TRIGGER IF NOT EXISTS trg_prompts_fts_insert
AFTER INSERT ON prompts
BEGIN
    INSERT INTO prompts_fts(prompt_id, slug, title, category, tags_text, description, content_md)
    VALUES (NEW.id, NEW.slug, NEW.title, NEW.category, NEW.tags_json, NEW.description, NEW.content_md);
END;

CREATE TRIGGER IF NOT EXISTS trg_prompts_fts_update
AFTER UPDATE ON prompts
BEGIN
    DELETE FROM prompts_fts WHERE prompt_id = OLD.id;
    INSERT INTO prompts_fts(prompt_id, slug, title, category, tags_text, description, content_md)
    VALUES (NEW.id, NEW.slug, NEW.title, NEW.category, NEW.tags_json, NEW.description, NEW.content_md);
END;

CREATE TRIGGER IF NOT EXISTS trg_prompts_fts_delete
AFTER DELETE ON prompts
BEGIN
    DELETE FROM prompts_fts WHERE prompt_id = OLD.id;
END;

-- 2. prompt_versions (Version History for 1-click Restore)
CREATE TABLE IF NOT EXISTS prompt_versions (
    id          TEXT PRIMARY KEY,
    prompt_id   TEXT NOT NULL REFERENCES prompts(id) ON DELETE CASCADE,
    version     INTEGER NOT NULL,
    title       TEXT NOT NULL,
    content_md  TEXT NOT NULL,
    change_note TEXT NULL,
    created_at  TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_prompt_versions_prompt
    ON prompt_versions(prompt_id, version DESC);

-- 3. skills (Full Antigravity Skill Packages: SKILL.md + scripts/ + references/ + resources/)
CREATE TABLE IF NOT EXISTS skills (
    id          TEXT PRIMARY KEY,
    slug        TEXT NOT NULL UNIQUE,
    name        TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    scope       TEXT NOT NULL DEFAULT 'PROJECT' CHECK (scope IN ('GLOBAL', 'PROJECT')),
    tags_json   TEXT NOT NULL DEFAULT '[]',
    version     INTEGER NOT NULL DEFAULT 1,
    created_at  TEXT NOT NULL,
    updated_at  TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_skills_scope_updated
    ON skills(scope, updated_at DESC);

CREATE TABLE IF NOT EXISTS skill_files (
    id            TEXT PRIMARY KEY,
    skill_id      TEXT NOT NULL REFERENCES skills(id) ON DELETE CASCADE,
    relative_path TEXT NOT NULL,
    content_text  TEXT NOT NULL,
    content_hash  TEXT NOT NULL,
    updated_at    TEXT NOT NULL,
    UNIQUE(skill_id, relative_path)
);
CREATE INDEX IF NOT EXISTS idx_skill_files_skill
    ON skill_files(skill_id, relative_path);

CREATE VIRTUAL TABLE IF NOT EXISTS skills_fts USING fts5(
    skill_id UNINDEXED,
    slug,
    name,
    description,
    tags_text,
    tokenize = 'unicode61 remove_diacritics 0'
);

CREATE TRIGGER IF NOT EXISTS trg_skills_fts_insert
AFTER INSERT ON skills
BEGIN
    INSERT INTO skills_fts(skill_id, slug, name, description, tags_text)
    VALUES (NEW.id, NEW.slug, NEW.name, NEW.description, NEW.tags_json);
END;

CREATE TRIGGER IF NOT EXISTS trg_skills_fts_update
AFTER UPDATE ON skills
BEGIN
    DELETE FROM skills_fts WHERE skill_id = OLD.id;
    INSERT INTO skills_fts(skill_id, slug, name, description, tags_text)
    VALUES (NEW.id, NEW.slug, NEW.name, NEW.description, NEW.tags_json);
END;

CREATE TRIGGER IF NOT EXISTS trg_skills_fts_delete
AFTER DELETE ON skills
BEGIN
    DELETE FROM skills_fts WHERE skill_id = OLD.id;
END;

-- 4. agent_rules (.agents/rules/*.md and AGENTS.md)
CREATE TABLE IF NOT EXISTS agent_rules (
    id           TEXT PRIMARY KEY,
    slug         TEXT NOT NULL UNIQUE,
    file_name    TEXT NOT NULL,
    title        TEXT NOT NULL,
    description  TEXT NOT NULL DEFAULT '',
    rule_kind    TEXT NOT NULL DEFAULT 'RULE_FILE' CHECK (rule_kind IN ('RULE_FILE', 'AGENTS_MD')),
    scope        TEXT NOT NULL DEFAULT 'PROJECT' CHECK (scope IN ('GLOBAL', 'PROJECT')),
    priority     INTEGER NOT NULL DEFAULT 100,
    content_md   TEXT NOT NULL,
    content_hash TEXT NOT NULL,
    version      INTEGER NOT NULL DEFAULT 1,
    created_at   TEXT NOT NULL,
    updated_at   TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_agent_rules_kind_priority
    ON agent_rules(rule_kind, priority ASC, file_name ASC);

CREATE VIRTUAL TABLE IF NOT EXISTS agent_rules_fts USING fts5(
    rule_id UNINDEXED,
    slug,
    file_name,
    title,
    description,
    content_md,
    tokenize = 'unicode61 remove_diacritics 0'
);

CREATE TRIGGER IF NOT EXISTS trg_agent_rules_fts_insert
AFTER INSERT ON agent_rules
BEGIN
    INSERT INTO agent_rules_fts(rule_id, slug, file_name, title, description, content_md)
    VALUES (NEW.id, NEW.slug, NEW.file_name, NEW.title, NEW.description, NEW.content_md);
END;

CREATE TRIGGER IF NOT EXISTS trg_agent_rules_fts_update
AFTER UPDATE ON agent_rules
BEGIN
    DELETE FROM agent_rules_fts WHERE rule_id = OLD.id;
    INSERT INTO agent_rules_fts(rule_id, slug, file_name, title, description, content_md)
    VALUES (NEW.id, NEW.slug, NEW.file_name, NEW.title, NEW.description, NEW.content_md);
END;

CREATE TRIGGER IF NOT EXISTS trg_agent_rules_fts_delete
AFTER DELETE ON agent_rules
BEGIN
    DELETE FROM agent_rules_fts WHERE rule_id = OLD.id;
END;

-- 5. workspaces (Global ~/.agents + Registered Local Project Workspaces)
CREATE TABLE IF NOT EXISTS workspaces (
    id             TEXT PRIMARY KEY,
    name           TEXT NOT NULL,
    root_path      TEXT NOT NULL,
    is_global      INTEGER NOT NULL DEFAULT 0 CHECK (is_global IN (0, 1)),
    last_synced_at TEXT NULL,
    created_at     TEXT NOT NULL,
    updated_at     TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_workspaces_global_updated
    ON workspaces(is_global DESC, updated_at DESC);

-- 6. workspace_rule_assignments (Enable/Disable per Workspace)
CREATE TABLE IF NOT EXISTS workspace_rule_assignments (
    workspace_id TEXT NOT NULL REFERENCES workspaces(id) ON DELETE CASCADE,
    rule_id      TEXT NOT NULL REFERENCES agent_rules(id) ON DELETE CASCADE,
    is_enabled   INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1)),
    updated_at   TEXT NOT NULL,
    PRIMARY KEY (workspace_id, rule_id)
);

-- 7. workspace_skill_assignments (Enable/Disable per Workspace)
CREATE TABLE IF NOT EXISTS workspace_skill_assignments (
    workspace_id TEXT NOT NULL REFERENCES workspaces(id) ON DELETE CASCADE,
    skill_id     TEXT NOT NULL REFERENCES skills(id) ON DELETE CASCADE,
    is_enabled   INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1)),
    updated_at   TEXT NOT NULL,
    PRIMARY KEY (workspace_id, skill_id)
);
