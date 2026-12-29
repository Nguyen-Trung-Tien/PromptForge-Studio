using System.Text.Json;
using System.Text.Json.Serialization;
using PromptForge.Domain.Entities;

namespace PromptForge.Domain.Models;

public static class StackPresetDefaults
{
    public static string GetDefaultStackForPlatform(string platform) =>
        platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase)
            ? "NEXTJS_NESTJS_DRIZZLE"
            : "DOTNET_10_WINUI3";

    public static string GetDefaultInfraModeForPlatform(string platform) =>
        platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase)
            ? "DOCKER_COMPOSE"
            : "LOCAL_EMBEDDED";

    public static IReadOnlyDictionary<string, string> GetDefaults(string stack)
    {
        var commonDefaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["repo_mode"] = "GREENFIELD",
            ["roles"] = "Admin, Member",
            ["i18n_locale"] = "vi-VN",
            ["ui_style"] = "FLUENT_MICA_ALT",
            ["theme_name"] = "GitHub Dark Fluent",
            ["theme_backbone"] = "#0D1117",
            ["theme_accent"] = "#2563EB"
        };

        if (stack.Equals("NEXTJS_NESTJS_DRIZZLE", StringComparison.OrdinalIgnoreCase))
        {
            var web = new Dictionary<string, string>(commonDefaults, StringComparer.OrdinalIgnoreCase)
            {
                ["frontend_stack"] = "Next.js 15 App Router + TypeScript",
                ["backend_stack"] = "NestJS 11 + OpenAPI",
                ["database_engine"] = "PostgreSQL 17",
                ["database_port"] = "5433",
                ["orm_framework"] = "Drizzle ORM",
                ["auth_strategy"] = "JWT + Refresh Token + RBAC",
                ["postgres_version"] = "17-alpine",
                ["core_entities"] = "Users, Workspaces, Projects, AuditLogs",
                ["error_prefix"] = "APP_",
                ["api_base_url"] = "http://localhost:3001/api/v1",
                ["deploy_target"] = "Docker Compose / Cloud Run"
            };
            return web;
        }

        if (stack.Equals("TAURI_RUST_REACT", StringComparison.OrdinalIgnoreCase))
        {
            var tauri = new Dictionary<string, string>(commonDefaults, StringComparer.OrdinalIgnoreCase)
            {
                ["dotnet_version"] = "Rust 1.85 + Tauri 2",
                ["ui_framework"] = "React 19 + TypeScript + Tauri 2",
                ["storage_engine"] = "SQLite WAL + FTS5",
                ["local_data_root"] = "%LOCALAPPDATA%\\PromptForgeApp",
                ["backup_retention_count"] = "5",
                ["error_dictionary_name"] = "ErrorCodes",
                ["packaging_tool"] = "Tauri Bundler (NSIS / MSI)"
            };
            return tauri;
        }

        // Default: DOTNET_10_WINUI3
        return new Dictionary<string, string>(commonDefaults, StringComparer.OrdinalIgnoreCase)
        {
            ["dotnet_version"] = ".NET 10 LTS",
            ["ui_framework"] = "WinUI 3 (Windows App SDK)",
            ["storage_engine"] = "SQLite WAL + FTS5",
            ["local_data_root"] = "%LOCALAPPDATA%\\PromptForgeStudio",
            ["backup_retention_count"] = "5",
            ["error_dictionary_name"] = "ErrorCodes",
            ["packaging_tool"] = "Modern Inno Setup (Unpackaged Self-Contained)"
        };
    }
}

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
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 1. Apply stack preset defaults first (lowest precedence)
        foreach (var kv in StackPresetDefaults.GetDefaults(Stack))
        {
            map[kv.Key] = kv.Value;
        }

        // 2. Apply user/project variables (override defaults)
        foreach (var kv in Variables)
        {
            if (!string.IsNullOrWhiteSpace(kv.Value))
            {
                map[kv.Key] = kv.Value;
            }
        }

        // Map camelCase wizard keys to snake_case template variables
        if (Variables.TryGetValue("repoMode", out var repoModeVal) && !string.IsNullOrWhiteSpace(repoModeVal))
        {
            map["repo_mode"] = repoModeVal;
        }

        // 3. Canonical top-level properties always win (prevents stale snake_case/camelCase shadowing)
        map["project_name"] = ProjectName;
        map["projectName"] = ProjectName;
        map["platform"] = Platform;
        map["platform_key"] = Platform;
        map["stack"] = Stack;
        map["infra_mode"] = InfraMode;
        map["infraMode"] = InfraMode;
        map["desktop_topology"] = DesktopTopology;
        map["desktopTopology"] = DesktopTopology;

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

public sealed record ManifestWizardOption(
    string Value,
    string LabelKey,
    string? TechRadarStackKey = null,
    string? PlatformScope = null);

public sealed record ManifestWizardField(
    string Key,
    string LabelKey,
    string FieldType, // "select" | "text"
    string? DefaultValue = null,
    string? PlatformScope = null,
    IReadOnlyList<ManifestWizardOption>? Options = null);

public sealed record ManifestWizardStep(
    string Id,
    string LabelKey,
    IReadOnlyList<ManifestWizardField> Fields);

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
    public IReadOnlyList<ManifestWizardStep> WizardSteps { get; init; } = [];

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

        var wizardSteps = ParseWizardSteps(root);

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
            Phases = phases.OrderBy(p => p.Order).ToList(),
            WizardSteps = wizardSteps.Count > 0 ? wizardSteps : GetDefaultWizardSteps()
        };
    }

    public static IReadOnlyList<ManifestWizardStep> GetDefaultWizardSteps() =>
    [
        new ManifestWizardStep(
            "core_identity",
            "Wizard_Step_Identity",
            [
                new ManifestWizardField("projectName", "Wizard_Field_ProjectName", "text", "PromptForge App"),
                new ManifestWizardField(
                    "platform",
                    "Wizard_Field_Platform",
                    "select",
                    "DESKTOP_NATIVE",
                    Options:
                    [
                        new ManifestWizardOption("DESKTOP_NATIVE", "Option_Platform_Desktop", "dotnet"),
                        new ManifestWizardOption("WEB_FULLSTACK", "Option_Platform_Web", "nextjs")
                    ]),
                new ManifestWizardField(
                    "repoMode",
                    "Wizard_Field_RepoMode",
                    "select",
                    "GREENFIELD",
                    Options:
                    [
                        new ManifestWizardOption("GREENFIELD", "Option_RepoMode_Greenfield"),
                        new ManifestWizardOption("BROWNFIELD_UPGRADE", "Option_RepoMode_Brownfield")
                    ])
            ]),
        new ManifestWizardStep(
            "topology_stack",
            "Wizard_Step_Stack",
            [
                new ManifestWizardField(
                    "infraMode",
                    "Wizard_Field_InfraMode",
                    "select",
                    "LOCAL_EMBEDDED",
                    Options:
                    [
                        new ManifestWizardOption("LOCAL_EMBEDDED", "Option_Infra_LocalEmbedded"),
                        new ManifestWizardOption("DOCKER_COMPOSE", "Option_Infra_DockerCompose", "postgresql")
                    ]),
                new ManifestWizardField(
                    "stack",
                    "Wizard_Field_Stack",
                    "select",
                    "DOTNET_10_WINUI3",
                    Options:
                    [
                        new ManifestWizardOption("DOTNET_10_WINUI3", "Option_Stack_DotNetWinUI3", "dotnet", "DESKTOP_NATIVE"),
                        new ManifestWizardOption("TAURI_RUST_REACT", "Option_Stack_Tauri", null, "DESKTOP_NATIVE"),
                        new ManifestWizardOption("NEXTJS_NESTJS_DRIZZLE", "Option_Stack_NextNestDrizzle", "nextjs", "WEB_FULLSTACK")
                    ]),
                new ManifestWizardField("database_port", "Wizard_Field_DatabasePort", "text", "5433", "WEB_FULLSTACK"),
                new ManifestWizardField("storage_engine", "Wizard_Field_StorageEngine", "text", "SQLite WAL + FTS5", "DESKTOP_NATIVE")
            ]),
        new ManifestWizardStep(
            "roles_i18n_ui",
            "Wizard_Step_RolesUi",
            [
                new ManifestWizardField("roles", "Wizard_Field_Roles", "text", "Admin, Member"),
                new ManifestWizardField(
                    "i18n_locale",
                    "Wizard_Field_I18n",
                    "select",
                    "vi-VN",
                    Options:
                    [
                        new ManifestWizardOption("vi-VN", "Option_Lang_Vi"),
                        new ManifestWizardOption("en-US", "Option_Lang_En"),
                        new ManifestWizardOption("bilingual", "Option_Lang_Bilingual")
                    ]),
                new ManifestWizardField(
                    "ui_style",
                    "Wizard_Field_UiStyle",
                    "select",
                    "FLUENT_MICA_ALT",
                    Options:
                    [
                        new ManifestWizardOption("FLUENT_MICA_ALT", "Option_UiStyle_FluentMica"),
                        new ManifestWizardOption("LINEAR_SOLID", "Option_UiStyle_LinearSolid")
                    ])
            ])
    ];

    private static List<ManifestWizardStep> ParseWizardSteps(JsonElement root)
    {
        var steps = new List<ManifestWizardStep>();
        if (!root.TryGetProperty("wizardSteps", out var stepsElem) || stepsElem.ValueKind != JsonValueKind.Array)
        {
            return steps;
        }

        foreach (var stepEl in stepsElem.EnumerateArray())
        {
            if (stepEl.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var stepId = GetProp(stepEl, "id") ?? $"step_{steps.Count}";
            var stepLabel = GetProp(stepEl, "labelKey") ?? stepId;
            var fields = new List<ManifestWizardField>();

            if (stepEl.TryGetProperty("fields", out var fieldsEl) && fieldsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var fieldEl in fieldsEl.EnumerateArray())
                {
                    if (fieldEl.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var key = GetProp(fieldEl, "key");
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        continue;
                    }

                    var labelKey = GetProp(fieldEl, "labelKey") ?? key;
                    var fieldType = GetProp(fieldEl, "fieldType") ?? "text";
                    var defaultValue = GetProp(fieldEl, "defaultValue");
                    var platformScope = GetProp(fieldEl, "platformScope");
                    List<ManifestWizardOption>? options = null;

                    if (fieldEl.TryGetProperty("options", out var optsEl) && optsEl.ValueKind == JsonValueKind.Array)
                    {
                        options = [];
                        foreach (var optEl in optsEl.EnumerateArray())
                        {
                            if (optEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(optEl.GetString()))
                            {
                                var v = optEl.GetString()!;
                                options.Add(new ManifestWizardOption(v, v));
                            }
                            else if (optEl.ValueKind == JsonValueKind.Object)
                            {
                                var v = GetProp(optEl, "value");
                                if (!string.IsNullOrWhiteSpace(v))
                                {
                                    options.Add(new ManifestWizardOption(
                                        v,
                                        GetProp(optEl, "labelKey") ?? v,
                                        GetProp(optEl, "techRadarStackKey"),
                                        GetProp(optEl, "platformScope")));
                                }
                            }
                        }
                    }

                    fields.Add(new ManifestWizardField(key, labelKey, fieldType, defaultValue, platformScope, options));
                }
            }

            steps.Add(new ManifestWizardStep(stepId, stepLabel, fields));
        }

        return steps;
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

public sealed record CompiledRunRecord(
    string Id,
    string ProjectId,
    string PackVersion,
    string PhasesSnapshotJson,
    string LintReportJson,
    string PhaseChecklistJson,
    string CreatedAt);

public sealed record PhaseChecklistItem(
    string Id,
    string PhaseKey,
    string Title,
    bool IsCompleted);

public sealed record FtsBlockSearchHit(
    PromptBlock Block,
    bool IsOverridden,
    double Rank);
