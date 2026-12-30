-- Migration 0003: Shared Prompt Repository & Project Type Classification (Web / Mobile / Desktop / App Native)
-- Tier 2 Create-Only: NEVER modify or delete after release.

ALTER TABLE prompts
    ADD COLUMN project_type TEXT NOT NULL DEFAULT 'ALL'
    CHECK (project_type IN ('ALL', 'WEB', 'MOBILE', 'DESKTOP', 'APP_NATIVE'));

ALTER TABLE prompts
    ADD COLUMN is_shared INTEGER NOT NULL DEFAULT 1
    CHECK (is_shared IN (0, 1));

CREATE INDEX IF NOT EXISTS idx_prompts_shared_project_type
    ON prompts(is_shared, project_type, updated_at DESC);
