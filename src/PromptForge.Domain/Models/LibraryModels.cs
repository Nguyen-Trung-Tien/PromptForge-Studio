namespace PromptForge.Domain.Models;

public sealed record PromptRenderResult(
    string RenderedMarkdown,
    IReadOnlyList<string> Variables,
    IReadOnlyList<string> UnresolvedVariables);

public enum SyncFileAction
{
    Unchanged = 0,
    Add = 1,
    Modify = 2,
    Delete = 3
}

public sealed record WorkspaceSyncFileDiff(
    string RelativePath,
    SyncFileAction Action,
    string? ExistingContent,
    string? ProposedContent,
    string? ExistingHash,
    string? ProposedHash,
    string SourceKind);

public sealed record WorkspaceSyncDiffPreview(
    string WorkspaceId,
    string WorkspaceName,
    string TargetRootPath,
    bool IsGlobal,
    IReadOnlyList<WorkspaceSyncFileDiff> Files)
{
    public int AddedCount => Files.Count(f => f.Action == SyncFileAction.Add);
    public int ModifiedCount => Files.Count(f => f.Action == SyncFileAction.Modify);
    public int DeletedCount => Files.Count(f => f.Action == SyncFileAction.Delete);
    public int UnchangedCount => Files.Count(f => f.Action == SyncFileAction.Unchanged);
    public bool HasChanges => AddedCount > 0 || ModifiedCount > 0 || DeletedCount > 0;
}

public sealed record WorkspaceSyncSummary(
    string WorkspaceId,
    string TargetRootPath,
    int WrittenCount,
    int DeletedCount,
    IReadOnlyList<string> ChangedRelativePaths);

public sealed record ScannedRuleFile(
    string Slug,
    string FileName,
    string Title,
    string RuleKind,
    string ContentMd);

public sealed record ScannedSkillPackage(
    string Slug,
    string Name,
    string Description,
    IReadOnlyList<(string RelativePath, string ContentText)> Files);

public sealed record WorkspaceScanResult(
    string TargetRootPath,
    bool IsGlobal,
    IReadOnlyList<ScannedRuleFile> Rules,
    IReadOnlyList<ScannedSkillPackage> Skills);

public sealed record WorkspaceImportSummary(
    int RulesImported,
    int SkillsImported,
    int SkillFilesImported);

public sealed record SharedPromptPackEntry(
    string Slug,
    string Title,
    string Category,
    string ProjectType,
    IReadOnlyList<string> Tags,
    string Description,
    string ContentMd);

public sealed record SharedPromptPack(
    int SchemaVersion,
    string PackName,
    string ExportedAt,
    IReadOnlyList<SharedPromptPackEntry> Prompts);
