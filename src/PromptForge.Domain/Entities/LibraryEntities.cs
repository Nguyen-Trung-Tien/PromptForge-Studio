namespace PromptForge.Domain.Entities;

public static class PromptProjectTypes
{
    public const string All = "ALL";
    public const string Web = "WEB";
    public const string Mobile = "MOBILE";
    public const string Desktop = "DESKTOP";
    public const string AppNative = "APP_NATIVE";

    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        Web => Web,
        Mobile => Mobile,
        Desktop => Desktop,
        AppNative or "APPNATIVE" or "NATIVE" => AppNative,
        _ => All
    };
}

public sealed record PromptItem(
    string Id,
    string Slug,
    string Title,
    string Category,
    IReadOnlyList<string> Tags,
    string Description,
    string ContentMd,
    bool IsFavorite,
    int Version,
    string CreatedAt,
    string UpdatedAt,
    string ProjectType = PromptProjectTypes.All,
    bool IsShared = true);

public sealed record PromptVersionRecord(
    string Id,
    string PromptId,
    int Version,
    string Title,
    string ContentMd,
    string? ChangeNote,
    string CreatedAt);

public sealed record SkillItem(
    string Id,
    string Slug,
    string Name,
    string Description,
    string Scope,
    IReadOnlyList<string> Tags,
    int Version,
    string CreatedAt,
    string UpdatedAt);

public sealed record SkillFileItem(
    string Id,
    string SkillId,
    string RelativePath,
    string ContentText,
    string ContentHash,
    string UpdatedAt);

public static class AgentRuleKinds
{
    public const string RuleFile = "RULE_FILE";
    public const string AgentsMd = "AGENTS_MD";
}

public static class AssetScopes
{
    public const string Global = "GLOBAL";
    public const string Project = "PROJECT";
}

public sealed record AgentRuleItem(
    string Id,
    string Slug,
    string FileName,
    string Title,
    string Description,
    string RuleKind,
    string Scope,
    int Priority,
    string ContentMd,
    string ContentHash,
    int Version,
    string CreatedAt,
    string UpdatedAt);

public sealed record WorkspaceItem(
    string Id,
    string Name,
    string RootPath,
    bool IsGlobal,
    string? LastSyncedAt,
    string CreatedAt,
    string UpdatedAt);

public sealed record WorkspaceRuleAssignment(
    string WorkspaceId,
    string RuleId,
    bool IsEnabled,
    string UpdatedAt);

public sealed record WorkspaceSkillAssignment(
    string WorkspaceId,
    string SkillId,
    bool IsEnabled,
    string UpdatedAt);
