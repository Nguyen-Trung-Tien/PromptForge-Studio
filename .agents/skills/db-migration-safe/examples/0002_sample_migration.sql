-- Example Append-Only Migration: 0002_add_pack_signature_metadata.sql
-- Tier 2 Create-Only: Never edit after merge.
ALTER TABLE knowledge_packs ADD COLUMN signature_key_id TEXT NULL;
ALTER TABLE knowledge_packs ADD COLUMN signature_value TEXT NULL;
