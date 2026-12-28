namespace PromptForge.Domain.Common;

public static class ErrorCodes
{
    // Config Upcaster
    public const string ConfigUpcastFailed = "CONFIG_UPCAST_FAILED";

    // Rule Engine
    public const string RuleCycleDetected = "RULE_CYCLE_DETECTED";
    public const string RuleConflictAmbiguous = "RULE_CONFLICT_AMBIGUOUS";

    // Compiler
    public const string TemplateLogicForbidden = "TEMPLATE_LOGIC_FORBIDDEN";

    // Linter
    public const string LintUnresolvedVar = "LINT_UNRESOLVED_VAR";
    public const string LintCrossPhaseMismatch = "LINT_CROSS_PHASE_MISMATCH";

    // Pack Sync
    public const string SyncHashMismatch = "SYNC_HASH_MISMATCH";
    public const string SyncAppVersionOutdated = "SYNC_APP_VERSION_OUTDATED";
    public const string SyncNetworkError = "SYNC_NETWORK_ERROR";
    public const string PackRollbackFailed = "PACK_ROLLBACK_FAILED";

    // Tech Radar
    public const string RadarFetchFailed = "RADAR_FETCH_FAILED";

    // AI Ingest
    public const string AiKeyMissing = "AI_KEY_MISSING";
    public const string AiQuotaExceeded = "AI_QUOTA_EXCEEDED";
    public const string AiFileTooLarge = "AI_FILE_TOO_LARGE";
    public const string AiInjectionBlocked = "AI_INJECTION_BLOCKED";

    // File I/O
    public const string IoPathDenied = "IO_PATH_DENIED";
    public const string IoSymlinkBlocked = "IO_SYMLINK_BLOCKED";
    public const string IoFileLocked = "IO_FILE_LOCKED";

    // Database
    public const string DbBusyTimeout = "DB_BUSY_TIMEOUT";
    public const string DbConcurrencyConflict = "DB_CONCURRENCY_CONFLICT";
    public const string DbMigrationFailed = "DB_MIGRATION_FAILED";
    public const string DbIntegrityError = "DB_INTEGRITY_ERROR";

    // Vault
    public const string VaultAccessDenied = "VAULT_ACCESS_DENIED";
    public const string VaultEncryptFailed = "VAULT_ENCRYPT_FAILED";
    public const string VaultDecryptFailed = "VAULT_DECRYPT_FAILED";

    // Validation
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ValidationRequiredField = "VALIDATION_REQUIRED_FIELD";
    public const string ValidationInvalidSort = "VALIDATION_INVALID_SORT";
    public const string ValidationSchemaFailed = "VALIDATION_SCHEMA_FAILED";

    // Internal
    public const string InternalError = "INTERNAL_ERROR";
    public const string InternalUnexpected = "INTERNAL_UNEXPECTED";
    public const string InternalCancelled = "INTERNAL_CANCELLED";

    // App Auto-Update
    public const string UpdateManifestInvalid = "UPDATE_MANIFEST_INVALID";
    public const string UpdateDownloadFailed = "UPDATE_DOWNLOAD_FAILED";
    public const string UpdateHashMismatch = "UPDATE_HASH_MISMATCH";
    public const string UpdateSizeMismatch = "UPDATE_SIZE_MISMATCH";
    public const string UpdateDiskSpaceLow = "UPDATE_DISK_SPACE_LOW";
    public const string UpdateInstallerLaunchFailed = "UPDATE_INSTALLER_LAUNCH_FAILED";

    public static IReadOnlyList<string> All { get; } =
    [
        ConfigUpcastFailed,
        RuleCycleDetected,
        RuleConflictAmbiguous,
        TemplateLogicForbidden,
        LintUnresolvedVar,
        LintCrossPhaseMismatch,
        SyncHashMismatch,
        SyncAppVersionOutdated,
        SyncNetworkError,
        PackRollbackFailed,
        RadarFetchFailed,
        AiKeyMissing,
        AiQuotaExceeded,
        AiFileTooLarge,
        AiInjectionBlocked,
        IoPathDenied,
        IoSymlinkBlocked,
        IoFileLocked,
        DbBusyTimeout,
        DbConcurrencyConflict,
        DbMigrationFailed,
        DbIntegrityError,
        VaultAccessDenied,
        VaultEncryptFailed,
        VaultDecryptFailed,
        ValidationFailed,
        ValidationRequiredField,
        ValidationInvalidSort,
        ValidationSchemaFailed,
        InternalError,
        InternalUnexpected,
        InternalCancelled,
        UpdateManifestInvalid,
        UpdateDownloadFailed,
        UpdateHashMismatch,
        UpdateSizeMismatch,
        UpdateDiskSpaceLow,
        UpdateInstallerLaunchFailed
    ];
}
