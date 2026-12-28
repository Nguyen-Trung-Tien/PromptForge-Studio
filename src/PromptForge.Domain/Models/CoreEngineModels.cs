using System.Text.Json;
using System.Text.Json.Serialization;
using PromptForge.Domain.Entities;

namespace PromptForge.Domain.Models;

public sealed record ProjectConfig
{
    public int SchemaVersion { get; init; } = 1;
    public string ProjectName { get; init; } = string.Empty;
    public string Platform { get; init; } = "DESKTOP_NATIVE";
    public string Stack { get; init; } = "DOTNET_10_WINUI3";
    public string InfraMode { get; init; } = "LOCAL_EMBEDDED";
    public string DesktopTopology { get; init; } = "LOCAL_EMBEDDED";
    public string? DesktopStack { get; init; }
    public string? WebStack { get; init; }
    public IReadOnlyList<string> DeclaredErrorCodes { get; init; } = [];
    public IReadOnlyDictionary<string, string> Variables { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> ToLookupDictionary()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["project_name"] = ProjectName,
            ["projectName"] = ProjectName,
            ["platform"] = Platform,
            ["platform_key"] = Platform,
            ["stack"] = Stack,
            ["infra_mode"] = InfraMode,
            ["infraMode"] = InfraMode,
            ["desktop_topology"] = DesktopTopology,
            ["desktopTopology"] = DesktopTopology
        };

        if (!string.IsNullOrWhiteSpace(DesktopStack))
        {
            map["desktop_stack"] = DesktopStack;
            map["desktopStack"] = DesktopStack;
        }

        if (!string.IsNullOrWhiteSpace(WebStack))
        {
            map["web_stack"] = WebStack;
            map["webStack"] = WebStack;
        }

        foreach (var kv in Variables)
        {
            map[kv.Key] = kv.Value;
        }

        return map;
    }

    public static ProjectConfig FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                vars[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }
            else if (prop.Value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                vars[prop.Name] = prop.Value.ToString();
            }
            else if (prop.Name.Equals("variables", StringComparison.OrdinalIgnoreCase) &&
                     prop.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var v in prop.Value.EnumerateObject())
                {
                    vars[v.Name] = v.Value.ValueKind == JsonValueKind.String
                        ? v.Value.GetString() ?? string.Empty
                        : v.Value.ToString();
                }
            }
        }

        var errorCodes = new List<string>();
        if (root.TryGetProperty("declaredErrorCodes", out var ecElem) && ecElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ecElem.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    errorCodes.Add(item.GetString()!);
                }
            }
        }

        return new ProjectConfig
        {
            SchemaVersion = root.TryGetProperty("schemaVersion", out var sv) && sv.TryGetInt32(out var svInt) ? svInt : 1,
            ProjectName = GetString(vars, "projectName", "project_name") ?? string.Empty,
            Platform = GetString(vars, "platform", "platform_key") ?? "DESKTOP_NATIVE",
            Stack = GetString(vars, "stack") ?? "DOTNET_10_WINUI3",
            InfraMode = GetString(vars, "infraMode", "infra_mode") ?? "LOCAL_EMBEDDED",
            DesktopTopology = GetString(vars, "desktopTopology", "desktop_topology") ?? "LOCAL_EMBEDDED",
            DesktopStack = GetString(vars, "desktopStack", "desktop_stack"),
            WebStack = GetString(vars, "webStack", "web_stack"),
            DeclaredErrorCodes = errorCodes,
            Variables = vars
        };
    }

    private static string? GetString(IReadOnlyDictionary<string, string> dict, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (dict.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                return val;
            }
        }

        return null;
    }
}

public sealed record ManifestPhase(string Key, int Order, string LabelKey);

public sealed record KnowledgePackManifest
{
    public string ManifestVersion { get; init; } = "1.0.0";
    public string MinAppVersion { get; init; } = "1.0.0";
    public string PackId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string PackVersion { get; init; } = "1.0.0";
    public string PublishedAt { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public IReadOnlyList<string> Platforms { get; init; } = [];
    public IReadOnlyList<ManifestPhase> Phases { get; init; } = [];

    public static KnowledgePackManifest Parse(string manifestJson)
    {
        using var doc = JsonDocument.Parse(manifestJson);
        var root = doc.RootElement;

        var platforms = new List<string>();
        if (root.TryGetProperty("platforms", out var platElem) && platElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in platElem.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    platforms.Add(item.GetString()!);
                }
                else if (item.ValueKind == JsonValueKind.Object &&
                         item.TryGetProperty("key", out var k) &&
                         k.ValueKind == JsonValueKind.String)
                {
                    platforms.Add(k.GetString()!);
                }
            }
        }

        var phases = new List<ManifestPhase>();
        if (root.TryGetProperty("phases", out var phaseElem) && phaseElem.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var item in phaseElem.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    var key = item.GetString()!;
                    phases.Add(new ManifestPhase(key, idx, key));
                }
                else if (item.ValueKind == JsonValueKind.Object &&
                         item.TryGetProperty("key", out var k) &&
                         k.ValueKind == JsonValueKind.String)
                {
                    var key = k.GetString()!;
                    var order = item.TryGetProperty("order", out var o) && o.TryGetInt32(out var oInt) ? oInt : idx;
                    var labelKey = item.TryGetProperty("labelKey", out var l) && l.ValueKind == JsonValueKind.String
                        ? l.GetString()!
                        : key;
                    phases.Add(new ManifestPhase(key, order, labelKey));
                }

                idx++;
            }
        }

        return new KnowledgePackManifest
        {
            ManifestVersion = GetProp(root, "manifestVersion") ?? "1.0.0",
            MinAppVersion = GetProp(root, "minAppVersion") ?? "1.0.0",
            PackId = GetProp(root, "packId") ?? string.Empty,
            Name = GetProp(root, "name") ?? GetProp(root, "packId") ?? string.Empty,
            PackVersion = GetProp(root, "packVersion") ?? "1.0.0",
            PublishedAt = GetProp(root, "publishedAt") ?? string.Empty,
            Sha256 = GetProp(root, "sha256") ?? string.Empty,
            Platforms = platforms,
            Phases = phases.OrderBy(p => p.Order).ToList()
        };
    }

    private static string? GetProp(JsonElement root, string name) =>
        root.TryGetProperty(name, out var elem) && elem.ValueKind == JsonValueKind.String
            ? elem.GetString()
            : null;
}

public sealed record ResolvedPromptBlock(
    PromptBlock BaseBlock,
    string EffectiveContentMd,
    bool IsOverridden,
    int SortOrder = 0);

public sealed record RuleTraceEntry(
    string RuleId,
    int Priority,
    string ActionType,
    string TargetBlockId,
    bool Matched,
    string Reason);

public sealed record BlockDecisionEntry(
    string BlockId,
    string Slug,
    bool Selected,
    string Reason,
    int TopologicalIndex);

public sealed record RuleWarning(
    string RuleId,
    string TargetBlockId,
    string? ErrorCode);

public sealed record RuleEvaluationResult(
    IReadOnlyList<PromptBlock> OrderedBlocks,
    IReadOnlyList<string> ExcludedBlockIds,
    IReadOnlyList<RuleWarning> Warnings,
    IReadOnlyList<RuleTraceEntry> RuleTraces);

public sealed record DryRunTrace(
    IReadOnlyList<RuleTraceEntry> MatchedRules,
    IReadOnlyList<RuleTraceEntry> SkippedRules,
    IReadOnlyList<BlockDecisionEntry> SelectedBlocks,
    IReadOnlyList<BlockDecisionEntry> ExcludedBlocks,
    IReadOnlyList<RuleWarning> Warnings);

public enum TokenizerEncoding
{
    O200kBase = 0,
    Cl100kBase = 1
}

public sealed record TokenCountResult(
    int TokenCount,
    TokenizerEncoding Encoding,
    double ElapsedMilliseconds);

public sealed record CompiledPhaseOutput(
    string PhaseKey,
    string LabelKey,
    int Order,
    string MarkdownContent,
    IReadOnlyList<string> BlockIds,
    IReadOnlyList<string> OverriddenBlockIds,
    int TokenCount);

public sealed record CompiledPromptBundle(
    string PackId,
    string PackVersion,
    ProjectConfig Config,
    IReadOnlyList<CompiledPhaseOutput> Phases,
    IReadOnlyList<RuleWarning> Warnings,
    int TotalTokens,
    DateTimeOffset CompiledAtUtc);

public enum LintSeverity
{
    Warning = 0,
    Error = 1
}

public sealed record LintIssue(
    string Code,
    LintSeverity Severity,
    string PhaseKey,
    int LineNumber,
    string? BlockId,
    IReadOnlyDictionary<string, string> Details);

public sealed record LintReport(
    bool IsValid,
    IReadOnlyList<LintIssue> Issues);

public enum ThreeWayMergeStatus
{
    NoChange = 0,
    CleanAutoMerged = 1,
    UserOverridePreserved = 2,
    ConflictDetected = 3
}

public sealed record ThreeWayConflictHunk(
    int BaseStartLine,
    int BaseEndLine,
    string BaseContent,
    string PackNewContent,
    string UserOverrideContent);

public sealed record ThreeWayDiffResult(
    ThreeWayMergeStatus Status,
    string? MergedContent,
    IReadOnlyList<ThreeWayConflictHunk> Conflicts);

public sealed record PackBlockPayload(
    string Id,
    string Slug,
    string PhaseKey,
    string PlatformKey,
    string Category,
    string Title,
    string ContentMd,
    string ContentHash,
    int Version = 1,
    bool IsActive = true);

public sealed record PackRulePayload(
    string Id,
    int Priority,
    string IfExprJson,
    string ActionType,
    string TargetBlockId,
    string? DependsOnBlockId,
    string? ErrorCode,
    bool IsActive = true);

public sealed record KnowledgePackPayload(
    KnowledgePackManifest Manifest,
    string RawManifestJson,
    string SourceUrl,
    string CanonicalBundleContent,
    IReadOnlyList<PackBlockPayload> Blocks,
    IReadOnlyList<PackRulePayload> Rules);

public sealed record PackHistoryRecord(
    string Id,
    string PackId,
    string PackVersion,
    string ManifestHash,
    string SnapshotJson,
    string ArchivedAt);

public sealed record PackSnapshot(
    KnowledgePack Pack,
    IReadOnlyList<PromptBlock> Blocks,
    IReadOnlyList<LogicRule> Rules);

public sealed record KnowledgeStagingItem(
    string Id,
    string SourceType,
    string TargetEntity,
    string? TargetId,
    string DiffPayloadJson,
    string Status,
    string? ReviewNote,
    string CreatedAt,
    string? ResolvedAt);

public sealed record AuditLogEntry(
    string CorrelationId,
    string Action,
    string EntityType,
    string? EntityId,
    string MetadataJson,
    string CreatedAt);

public sealed record PackSyncSummary(
    string PackId,
    string OldVersion,
    string NewVersion,
    string HistoryId,
    int UpdatedBlocks,
    int AutoMergedOverrides,
    int StagedConflicts,
    int UpdatedRules);

public sealed record PackRollbackSummary(
    string PackId,
    string RestoredVersion,
    string HistoryId,
    int RestoredBlocks,
    int RestoredRules);

public sealed record StagingProposalDto(
    [property: JsonPropertyName("blocks")] IReadOnlyList<ProposedBlockDto> Blocks,
    [property: JsonPropertyName("rules")] IReadOnlyList<ProposedRuleDto> Rules);

public sealed record ProposedBlockDto(
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("phaseKey")] string PhaseKey,
    [property: JsonPropertyName("platformKey")] string PlatformKey,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("contentMd")] string ContentMd);

public sealed record ProposedRuleDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("priority")] int Priority,
    [property: JsonPropertyName("ifExprJson")] string IfExprJson,
    [property: JsonPropertyName("actionType")] string ActionType,
    [property: JsonPropertyName("targetBlockId")] string TargetBlockId,
    [property: JsonPropertyName("dependsOnBlockId")] string? DependsOnBlockId,
    [property: JsonPropertyName("errorCode")] string? ErrorCode);
