# 04 — IPC / Core Service Contracts, Ports & Error Dictionary

> **Phiên bản tài liệu:** `V2.1 FINAL` | **Quy tắc khóa cứng:** Core Services **CẤM** trả chuỗi thông báo lỗi văn bản cứng cho user; mọi lỗi đi qua `Result<T, AppError>` + `ERROR_CODES` ánh xạ 1-1 sang `.resw`.

---

## 1. Chuẩn giao tiếp giữa UI (ViewModels) và Core Services

Mọi lời gọi từ `PromptForge.App` (ViewModels) xuống `PromptForge.Application` đều bất đồng bộ (`Task<Result<T, AppError>>`), bắt buộc nhận `CancellationToken` và mang theo `correlationId` (GUID v7/v4):

```csharp
public sealed record AppError(
    string Code,                                    // Bắt buộc thuộc ErrorCodes
    string CorrelationId,                           // Dùng để tra cứu log & Diagnostic Bundle
    IReadOnlyDictionary<string, string>? Params = null, // Tham số nội suy vào chuỗi .resw (vd: blockSlug, minAppVersion)
    string? TechnicalDetail = null                  // Chỉ ghi vào structured log, KHÔNG hiển thị thô cho user
);

public readonly record struct Result<T, TError>
{
    public bool IsSuccess { get; }
    public T? Value { get; }
    public TError? Error { get; }
}
```

- **Hiển thị phía UI:** `IErrorLocalizationService` ánh xạ `error.Code` -> khóa `Error_<CODE>` trong `Strings/vi-VN/Resources.resw` và `Strings/en-US/Resources.resw`, đồng thời cung cấp nút **Copy `correlationId`** trong mọi trạng thái lỗi.

---

## 2. Từ điển `ERROR_CODES` (Ánh xạ 1-1 sang `.resw`)

| Nhóm | Mã lỗi (`ErrorCodes`) | Ý nghĩa & Hành động phục hồi | Khóa `.resw` |
| :--- | :--- | :--- | :--- |
| **Config Upcaster** | `CONFIG_UPCAST_FAILED` | Không thể nâng cấp `ProjectConfig` từ schema cũ lên hiện tại. | `Error_CONFIG_UPCAST_FAILED` |
| **Rule Engine** | `RULE_CYCLE_DETECTED` | `GraphValidator` phát hiện chu trình phụ thuộc trong `logic_rules`. | `Error_RULE_CYCLE_DETECTED` |
| **Rule Engine** | `RULE_CONFLICT_AMBIGUOUS` | 2 luật cùng `priority` kích hoạt `REQUIRE` và `EXCLUDE` cho cùng 1 block (Fail-fast). | `Error_RULE_CONFLICT_AMBIGUOUS` |
| **Compiler** | `TEMPLATE_LOGIC_FORBIDDEN` | Phát hiện cú pháp `if/else` hoặc vòng lặp trong `content_md`. | `Error_TEMPLATE_LOGIC_FORBIDDEN` |
| **Linter** | `LINT_UNRESOLVED_VAR` | Còn sót biến `{{...}}` hoặc `[Điền...]` chưa được thay thế. | `Error_LINT_UNRESOLVED_VAR` |
| **Linter** | `LINT_CROSS_PHASE_MISMATCH` | Contract Snapshot giữa các Phase mâu thuẫn (stack, error codes, entities, auth). | `Error_LINT_CROSS_PHASE_MISMATCH` |
| **Pack Sync** | `SYNC_HASH_MISMATCH` | SHA-256 của Manifest hoặc `content_hash` của Block không khớp. | `Error_SYNC_HASH_MISMATCH` |
| **Pack Sync** | `SYNC_APP_VERSION_OUTDATED` | `currentAppVersion < pack.minAppVersion`, cần cập nhật App trước. | `Error_SYNC_APP_VERSION_OUTDATED` |
| **Pack Sync** | `SYNC_NETWORK_ERROR` | Lỗi mạng/timeout/HTTP không hợp lệ khi tải Knowledge Pack. | `Error_SYNC_NETWORK_ERROR` |
| **Pack Sync** | `PACK_ROLLBACK_FAILED` | Không thể khôi phục snapshot từ `pack_history`. | `Error_PACK_ROLLBACK_FAILED` |
| **Tech Radar** | `RADAR_FETCH_FAILED` | Không gọi được `endoflife.date` / NuGet / npm / GitHub Advisory (giữ cache cũ). | `Error_RADAR_FETCH_FAILED` |
| **AI Ingest** | `AI_KEY_MISSING` | Chưa cấu hình API Key trong OS Secret Vault cho provider đang chọn. | `Error_AI_KEY_MISSING` |
| **AI Ingest** | `AI_QUOTA_EXCEEDED` | Provider LLM báo HTTP 429 hoặc vượt hạn mức token/billing. | `Error_AI_QUOTA_EXCEEDED` |
| **AI Ingest** | `AI_FILE_TOO_LARGE` | File tài liệu đầu vào vượt quá giới hạn cứng `2MB` (`2,097,152 bytes`). | `Error_AI_FILE_TOO_LARGE` |
| **AI Ingest** | `AI_INJECTION_BLOCKED` | Lớp phòng thủ phát hiện dấu hiệu Prompt Injection hoặc ký tự điều khiển nguy hiểm. | `Error_AI_INJECTION_BLOCKED` |
| **File I/O** | `IO_PATH_DENIED` | `FileSystemGuard` chặn đường dẫn thoát root, UNC hoặc prefix giả. | `Error_IO_PATH_DENIED` |
| **File I/O** | `IO_SYMLINK_BLOCKED` | `FileSystemGuard` chặn symlink/junction (`ReparsePoint`) trỏ ra ngoài thư mục gốc. | `Error_IO_SYMLINK_BLOCKED` |
| **File I/O** | `IO_FILE_LOCKED` | Tệp đích đang bị tiến trình khác khóa khi đọc/ghi. | `Error_IO_FILE_LOCKED` |
| **Database** | `DB_BUSY_TIMEOUT` | SQLite vượt quá `busy_timeout=5000ms` hoặc writer queue bị hủy. | `Error_DB_BUSY_TIMEOUT` |
| **Database** | `DB_CONCURRENCY_CONFLICT` | Xung đột Optimistic Locking (`projects.version` đã thay đổi). | `Error_DB_CONCURRENCY_CONFLICT` |
| **Database** | `DB_MIGRATION_FAILED` | Lỗi khi chạy migration append-only (đã tự động sao lưu trước đó). | `Error_DB_MIGRATION_FAILED` |
| **Database** | `DB_INTEGRITY_ERROR` | Vi phạm ràng buộc Foreign Key hoặc Unique trong SQLite. | `Error_DB_INTEGRITY_ERROR` |
| **Vault** | `VAULT_ACCESS_DENIED` | Không thể truy cập Windows DPAPI / Credential Manager. | `Error_VAULT_ACCESS_DENIED` |
| **Vault** | `VAULT_ENCRYPT_FAILED` | Lỗi mã hóa hoặc ghi tệp `vault/secrets.bin` bằng Windows DPAPI. | `Error_VAULT_ENCRYPT_FAILED` |
| **Vault** | `VAULT_DECRYPT_FAILED` | Dữ liệu mã hóa DPAPI bị hỏng hoặc không thuộc tài khoản Windows hiện tại. | `Error_VAULT_DECRYPT_FAILED` |
| **Validation** | `VALIDATION_FAILED` | Dữ liệu đầu vào không hợp lệ theo quy tắc kiểm định nghiệp vụ. | `Error_VALIDATION_FAILED` |
| **Validation** | `VALIDATION_REQUIRED_FIELD` | Thiếu trường bắt buộc trên Wizard hoặc biểu mẫu. | `Error_VALIDATION_REQUIRED_FIELD` |
| **Validation** | `VALIDATION_INVALID_SORT` | Tên cột sắp xếp không nằm trong whitelist `ORDER BY`. | `Error_VALIDATION_INVALID_SORT` |
| **Validation** | `VALIDATION_SCHEMA_FAILED` | Payload JSON (Pack, AST, LLM Structured Output) sai schema. | `Error_VALIDATION_SCHEMA_FAILED` |
| **Internal** | `INTERNAL_ERROR` | Lỗi hệ thống nội bộ không thể phục hồi ở tầng lõi. | `Error_INTERNAL_ERROR` |
| **Internal** | `INTERNAL_UNEXPECTED` | Lỗi không mong đợi đã được bắt tại boundary và ghi log kèm `correlationId`. | `Error_INTERNAL_UNEXPECTED` |
| **Internal** | `INTERNAL_CANCELLED` | Tác vụ đã bị hủy chủ động qua `CancellationToken`. | `Error_INTERNAL_CANCELLED` |
| **Update** | `UPDATE_MANIFEST_INVALID` | Tệp mô tả cập nhật (`latest.json`) sai định dạng hoặc không hợp lệ. | `Error_UPDATE_MANIFEST_INVALID` |
| **Update** | `UPDATE_DOWNLOAD_FAILED` | Tải bộ cài cập nhật thất bại sau nhiều lần thử. | `Error_UPDATE_DOWNLOAD_FAILED` |
| **Update** | `UPDATE_HASH_MISMATCH` | Mã SHA-256 tệp cài đặt không khớp manifest (tự động xóa tệp lỗi). | `Error_UPDATE_HASH_MISMATCH` |
| **Update** | `UPDATE_SIZE_MISMATCH` | Kích thước tệp cài đặt không khớp manifest. | `Error_UPDATE_SIZE_MISMATCH` |
| **Update** | `UPDATE_DISK_SPACE_LOW` | Dung lượng ổ đĩa không đủ tối thiểu 3x kích thước bộ cài. | `Error_UPDATE_DISK_SPACE_LOW` |
| **Update** | `UPDATE_INSTALLER_LAUNCH_FAILED` | Không thể khởi chạy trình cài đặt cập nhật Inno Setup. | `Error_UPDATE_INSTALLER_LAUNCH_FAILED` |

---

## 3. Đặc tả Interfaces & Hexagonal Ports (`PromptForge.Application.Ports`)

```csharp
// 1. Config Upcaster Pipeline
public interface IConfigUpcaster
{
    Result<UpcastedConfig, AppError> Upcast(string rawConfigJson, int fromVersion, int targetVersion);
}

// 2. DAG Graph Validator
public interface IGraphValidator
{
    Result<IReadOnlyList<string>, AppError> ValidateAndTopoSort(IReadOnlyList<LogicRule> rules);
}

// 3. Deterministic DAG Rule Engine
public interface IRuleEngineService
{
    Task<Result<RuleEvaluationResult, AppError>> EvaluateAsync(
        ProjectConfig config,
        string packId,
        CancellationToken ct);
}

// 4. Dry-Run Simulator (không ghi DB)
public interface IDryRunSimulator
{
    Task<Result<DryRunTraceReport, AppError>> SimulateAsync(
        ProjectConfig hypotheticalConfig,
        string packId,
        CancellationToken ct);
}

// 5. Strict Prompt Compiler
public interface IPromptCompilerService
{
    Task<Result<CompiledPromptBundle, AppError>> CompileAsync(
        ProjectConfig config,
        string packId,
        CancellationToken ct);
}

// 6. Cross-Phase Contract Linter
public interface ICrossPhaseContractLinter
{
    Result<LintReport, AppError> Lint(CompiledPromptBundle bundle);
}

// 7. Offline Token Counter (Microsoft.ML.Tokenizers)
public interface ITokenCounterService
{
    TokenCountResult CountTokens(string text, TokenizerEncoding encoding = TokenizerEncoding.O200kBase);
}

// 8. Knowledge Pack Sync & Rollback (Tầng 1)
public interface IKnowledgeSyncService
{
    Task<Result<PackSyncPreview, AppError>> CheckForUpdatesAsync(string registryUrl, CancellationToken ct);
    Task<Result<PackSyncSummary, AppError>> ApplySyncAsync(string sourceUriOrZipPath, CancellationToken ct);
    Task<Result<PackRollbackSummary, AppError>> RollbackAsync(string historyId, CancellationToken ct);
}

// 9. Live Tech Radar (Tầng 2)
public interface ITechRadarService
{
    Task<Result<IReadOnlyList<TechRadarItem>, AppError>> RefreshRadarAsync(
        IProgress<RadarScanProgress>? progress,
        CancellationToken ct);
    Task<Result<IReadOnlyList<TechRadarItem>, AppError>> GetCachedItemsAsync(CancellationToken ct);
}

// 10. Hexagonal LLM Provider Port (Cloud BYOK + Local Ollama/LM Studio)
public interface ILlmProviderPort
{
    string ProviderKey { get; } // "openai" | "gemini" | "claude" | "ollama-compatible"
    Task<Result<StagingProposalDto, AppError>> ExtractKnowledgeAsync(
        SanitizedDocument document,
        LlmRequestOptions options,
        CancellationToken ct);
    Task<Result<IReadOnlyList<LlmModelInfo>, AppError>> ListAvailableModelsAsync(CancellationToken ct);
}

// 11. Local Repo Scanner (Read-Only qua FileSystemGuard)
public interface ILocalRepoScanner
{
    Task<Result<RepoScanSummary, AppError>> ScanAsync(string repoRootPath, CancellationToken ct);
}

// 12. OS Secret Vault (Windows DPAPI / Credential Manager)
public interface ISecretStorePort
{
    Task<Result<Unit, AppError>> SetSecretAsync(string keyName, string plaintextValue, CancellationToken ct);
    Task<Result<string?, AppError>> GetSecretAsync(string keyName, CancellationToken ct);
    Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct);
    Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct);
}

// 13. Backup Retention Manager (tối đa 5 bản)
public interface IBackupRetentionManager
{
    Task<Result<BackupRecord, AppError>> CreateBackupAsync(string reason, CancellationToken ct);
    Task<Result<IReadOnlyList<BackupRecord>, AppError>> ListBackupsAsync(CancellationToken ct);
}

// 14. Diagnostic Bundle Exporter (Scrubbed .zip)
public interface IDiagnosticBundleService
{
    Task<Result<string, AppError>> ExportBundleAsync(string destinationZipPath, CancellationToken ct);
}
```
