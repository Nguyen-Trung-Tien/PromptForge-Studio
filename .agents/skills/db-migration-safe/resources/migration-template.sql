-- Migration: NNNN_<short_snake_case_description>.sql
-- Precondition: BackupRetentionManager ran Online Backup before applying.
-- Rules: Idempotent where possible, foreign_keys=ON, no destructive drop without backup.

BEGIN TRANSACTION;

-- Write DDL here

COMMIT;
