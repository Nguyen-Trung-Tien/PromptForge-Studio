using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.Application.Ports;

public interface ILibraryRepository
{
    // Prompts
    Task<Result<IReadOnlyList<PromptItem>, AppError>> SearchPromptsAsync(
        string? query = null,
        string? category = null,
        bool favoritesOnly = false,
        string? projectType = null,
        bool sharedOnly = false,
        CancellationToken ct = default);

    Task<Result<PromptItem?, AppError>> GetPromptByIdAsync(string id, CancellationToken ct = default);

    Task<Result<PromptItem, AppError>> UpsertPromptAsync(
        PromptItem prompt,
        string? changeNote = null,
        CancellationToken ct = default);

    Task<Result<bool, AppError>> DeletePromptAsync(string id, CancellationToken ct = default);

    Task<Result<IReadOnlyList<PromptVersionRecord>, AppError>> GetPromptVersionsAsync(
        string promptId,
        CancellationToken ct = default);

    Task<Result<PromptItem, AppError>> RestorePromptVersionAsync(
        string promptId,
        string versionId,
        CancellationToken ct = default);

    // Skills (Folder packages: SKILL.md + scripts/ + references/ + resources/)
    Task<Result<IReadOnlyList<SkillItem>, AppError>> SearchSkillsAsync(
        string? query = null,
        string? scope = null,
        CancellationToken ct = default);

    Task<Result<SkillItem?, AppError>> GetSkillByIdAsync(string id, CancellationToken ct = default);

    Task<Result<SkillItem?, AppError>> GetSkillBySlugAsync(string slug, CancellationToken ct = default);

    Task<Result<SkillItem, AppError>> UpsertSkillAsync(SkillItem skill, CancellationToken ct = default);

    Task<Result<bool, AppError>> DeleteSkillAsync(string id, CancellationToken ct = default);

    Task<Result<IReadOnlyList<SkillFileItem>, AppError>> GetSkillFilesAsync(
        string skillId,
        CancellationToken ct = default);

    Task<Result<SkillFileItem, AppError>> UpsertSkillFileAsync(
        SkillFileItem file,
        CancellationToken ct = default);

    Task<Result<bool, AppError>> DeleteSkillFileAsync(
        string skillId,
        string relativePath,
        CancellationToken ct = default);

    // Agent Rules (.agents/rules/*.md & AGENTS.md)
    Task<Result<IReadOnlyList<AgentRuleItem>, AppError>> SearchRulesAsync(
        string? query = null,
        string? ruleKind = null,
        string? scope = null,
        CancellationToken ct = default);

    Task<Result<AgentRuleItem?, AppError>> GetRuleByIdAsync(string id, CancellationToken ct = default);

    Task<Result<AgentRuleItem?, AppError>> GetRuleBySlugAsync(string slug, CancellationToken ct = default);

    Task<Result<AgentRuleItem, AppError>> UpsertRuleAsync(AgentRuleItem rule, CancellationToken ct = default);

    Task<Result<bool, AppError>> DeleteRuleAsync(string id, CancellationToken ct = default);

    // Workspaces (Global ~/.agents + Local Project Workspaces) & Assignments
    Task<Result<IReadOnlyList<WorkspaceItem>, AppError>> GetWorkspacesAsync(CancellationToken ct = default);

    Task<Result<WorkspaceItem?, AppError>> GetWorkspaceByIdAsync(string id, CancellationToken ct = default);

    Task<Result<WorkspaceItem, AppError>> UpsertWorkspaceAsync(WorkspaceItem workspace, CancellationToken ct = default);

    Task<Result<bool, AppError>> DeleteWorkspaceAsync(string id, CancellationToken ct = default);

    Task<Result<IReadOnlyList<WorkspaceRuleAssignment>, AppError>> GetWorkspaceRuleAssignmentsAsync(
        string workspaceId,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<WorkspaceSkillAssignment>, AppError>> GetWorkspaceSkillAssignmentsAsync(
        string workspaceId,
        CancellationToken ct = default);

    Task<Result<bool, AppError>> SetWorkspaceRuleEnabledAsync(
        string workspaceId,
        string ruleId,
        bool isEnabled,
        CancellationToken ct = default);

    Task<Result<bool, AppError>> SetWorkspaceSkillEnabledAsync(
        string workspaceId,
        string skillId,
        bool isEnabled,
        CancellationToken ct = default);

    Task<Result<bool, AppError>> MarkWorkspaceSyncedAsync(
        string workspaceId,
        string syncedAtIso,
        CancellationToken ct = default);
}

public interface IAntigravityWorkspaceSyncService
{
    string GetDefaultGlobalAgentsRoot();

    Task<Result<WorkspaceScanResult, AppError>> ScanWorkspaceAsync(
        string rootPath,
        bool isGlobal,
        CancellationToken ct = default);

    Task<Result<WorkspaceImportSummary, AppError>> ImportScannedWorkspaceAsync(
        string workspaceId,
        WorkspaceScanResult scanResult,
        CancellationToken ct = default);

    Task<Result<WorkspaceSyncDiffPreview, AppError>> PreviewSyncAsync(
        string workspaceId,
        CancellationToken ct = default);

    Task<Result<WorkspaceSyncSummary, AppError>> ApplySyncAsync(
        string workspaceId,
        bool removeDisabledManagedFiles = true,
        CancellationToken ct = default);

    Task<Result<SkillItem, AppError>> ImportSkillFolderAsync(
        string folderPath,
        string scope,
        CancellationToken ct = default);

    Task<Result<int, AppError>> ExportSkillFolderAsync(
        string skillId,
        string destinationParentFolder,
        CancellationToken ct = default);
}
