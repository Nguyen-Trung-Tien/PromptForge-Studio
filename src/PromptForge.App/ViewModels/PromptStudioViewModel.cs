using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.ViewModels;

public sealed partial class PromptStudioViewModel : ObservableObject, INavigationGuard, IActivatableViewModel
{
    private readonly IKnowledgeRepository _repo;
    private readonly IRuleEngineService _ruleEngine;
    private readonly IPromptCompilerService _compiler;
    private readonly ICrossPhaseContractLinter _linter;
    private readonly IConfigUpcaster _upcaster;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;
    private readonly AppStateService _appState;
    private readonly ILogger<PromptStudioViewModel> _logger;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _compileDebounceCts;
    private long _compileSequenceId;
    private Action<Action> _dispatchToUi = static a => a();

    public void SetUiDispatcher(Action<Action> dispatcher) => _dispatchToUi = dispatcher;

    private KnowledgePack? _activePack;
    private KnowledgePackManifest? _manifest;
    private ProjectRecord? _currentProject;
    private Dictionary<string, string> _wizardValues = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _savedWizardValues = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial AppError? FatalError { get; set; }
    [ObservableProperty] public partial bool IsExportLocked { get; set; }
    [ObservableProperty] public partial string ExportLockReason { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsRawMarkdownMode { get; set; }
    [ObservableProperty] public partial bool HasUnsavedChanges { get; set; }
    [ObservableProperty] public partial TokenizerEncoding SelectedEncoding { get; set; } = TokenizerEncoding.O200kBase;
    [ObservableProperty] public partial int ActivePhaseIndex { get; set; }
    [ObservableProperty] public partial string ActivePhaseMarkdown { get; set; } = string.Empty;
    [ObservableProperty] public partial int ActivePhaseTokens { get; set; }
    [ObservableProperty] public partial int TotalTokens { get; set; }
    [ObservableProperty] public partial double LastCompileMs { get; set; }
    [ObservableProperty] public partial bool IsSavingSnapshot { get; set; }

    public CompiledPromptBundle? LatestBundle { get; private set; }
    public LintReport? LatestLintReport { get; private set; }
    public RuleEvaluationResult? LatestRuleEvaluation { get; private set; }
    public KnowledgePackManifest? ActiveManifest => _manifest;
    public ProjectRecord? CurrentProject => _currentProject;

    public ObservableCollection<CompiledPhaseOutput> Phases { get; } = [];
    public ObservableCollection<LintIssue> LintIssues { get; } = [];
    public ObservableCollection<TechRadarItem> RadarItems { get; } = [];
    public ObservableCollection<string> RuleAlerts { get; } = [];

    public event EventHandler? WizardSchemaLoaded;
    public event EventHandler<string>? PreviewContentUpdated;

    public PromptStudioViewModel(
        IKnowledgeRepository repo,
        IRuleEngineService ruleEngine,
        IPromptCompilerService compiler,
        ICrossPhaseContractLinter linter,
        IConfigUpcaster upcaster,
        ILocalizationService loc,
        DialogService dialogService,
        ToastService toastService,
        AppStateService appState,
        ILogger<PromptStudioViewModel> logger)
    {
        _repo = repo;
        _ruleEngine = ruleEngine;
        _compiler = compiler;
        _linter = linter;
        _upcaster = upcaster;
        _loc = loc;
        _dialogService = dialogService;
        _toastService = toastService;
        _appState = appState;
        _logger = logger;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadWorkspaceAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        _compileDebounceCts?.Cancel();
        _compileDebounceCts?.Dispose();
        _compileDebounceCts = null;

        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await LoadWorkspaceAsync(ct);
    }

    public async Task<bool> CanLeaveAsync()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        var choice = await _dialogService.ShowDirtyGuardAsync();
        if (choice == DirtyLeaveChoice.Stay)
        {
            return false;
        }

        if (choice == DirtyLeaveChoice.SaveAndLeave)
        {
            var saved = await SaveSnapshotAsync();
            if (!saved)
            {
                return false;
            }
        }

        HasUnsavedChanges = false;
        return true;
    }

    private static readonly HashSet<string> CanonicalAliasKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "project_name", "platform_key", "infra_mode", "desktop_topology", "desktopTopology",
        "desktop_stack", "desktopStack", "web_stack", "webStack", "schemaVersion"
    };

    public string GetWizardValue(string key, string fallback = "")
    {
        return _wizardValues.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;
    }

    public IReadOnlyDictionary<string, string> GetAllWizardValues() => _wizardValues;

    public void SetWizardValue(string key, string value, bool markDirty = true)
    {
        if (_wizardValues.TryGetValue(key, out var existing) && string.Equals(existing, value, StringComparison.Ordinal))
        {
            return;
        }

        var previousStack = GetWizardValue("stack", "DOTNET_10_WINUI3");
        _wizardValues[key] = value;

        if (key.Equals("platform", StringComparison.OrdinalIgnoreCase))
        {
            var newStack = StackPresetDefaults.GetDefaultStackForPlatform(value);
            var newInfra = StackPresetDefaults.GetDefaultInfraModeForPlatform(value);

            // Check if current stack is still valid for the new platform via manifest options
            var stackField = _manifest?.WizardSteps
                .SelectMany(s => s.Fields)
                .FirstOrDefault(f => f.Key.Equals("stack", StringComparison.OrdinalIgnoreCase));
            var currentStack = GetWizardValue("stack", string.Empty);
            var isCurrentStackValid = stackField?.Options?.Any(o =>
                o.Value.Equals(currentStack, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(o.PlatformScope) || o.PlatformScope.Equals(value, StringComparison.OrdinalIgnoreCase))) == true;

            if (!isCurrentStackValid)
            {
                _wizardValues["stack"] = newStack;
                ApplyStackPresetDefaults(previousStack, newStack);
            }

            if (value.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase))
            {
                _wizardValues["infraMode"] = "LOCAL_EMBEDDED";
            }
            else if (GetWizardValue("infraMode", "LOCAL_EMBEDDED").Equals("LOCAL_EMBEDDED", StringComparison.OrdinalIgnoreCase))
            {
                _wizardValues["infraMode"] = newInfra;
            }
        }
        else if (key.Equals("stack", StringComparison.OrdinalIgnoreCase))
        {
            ApplyStackPresetDefaults(previousStack, value);
        }

        if (markDirty)
        {
            RecomputeDirtyState();
        }

        ScheduleDebouncedCompile();
    }

    private void ApplyStackPresetDefaults(string oldStack, string newStack)
    {
        var oldDefaults = StackPresetDefaults.GetDefaults(oldStack);
        var newDefaults = StackPresetDefaults.GetDefaults(newStack);

        foreach (var kv in newDefaults)
        {
            if (!_wizardValues.TryGetValue(kv.Key, out var current) ||
                string.IsNullOrWhiteSpace(current) ||
                (oldDefaults.TryGetValue(kv.Key, out var oldDef) && string.Equals(current, oldDef, StringComparison.Ordinal)))
            {
                _wizardValues[kv.Key] = kv.Value;
            }
        }
    }

    private void RecomputeDirtyState()
    {
        if (_savedWizardValues.Count != _wizardValues.Count)
        {
            HasUnsavedChanges = true;
            return;
        }

        foreach (var kv in _wizardValues)
        {
            if (!_savedWizardValues.TryGetValue(kv.Key, out var saved) ||
                !string.Equals(saved, kv.Value, StringComparison.Ordinal))
            {
                HasUnsavedChanges = true;
                return;
            }
        }

        HasUnsavedChanges = false;
    }

    public void ApplyThemePalette(ThemePaletteSpec spec)
    {
        _wizardValues["theme_name"] = spec.Name;
        _wizardValues["theme_backbone"] = spec.BackboneHex;
        _wizardValues["theme_accent"] = spec.AccentHex;
        HasUnsavedChanges = true;
        ScheduleDebouncedCompile();
        _toastService.Show(_loc.GetString("ThemeAdvisor_Title"), spec.Name, ToastSeverity.Success);
    }

    public string GetNextSuggestedPhaseKey()
    {
        var maxIdx = -1;
        if (_manifest is not null)
        {
            foreach (var p in _manifest.Phases)
            {
                if (p.Key.StartsWith("phase_", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(p.Key[6..], out var num) &&
                    num > maxIdx)
                {
                    maxIdx = num;
                }
            }
        }

        return $"phase_{maxIdx + 1}";
    }

    public async Task<bool> AddPhaseAsync(string rawPhaseKey)
    {
        if (_activePack is null || _manifest is null) return false;

        var normalizedKey = System.Text.RegularExpressions.Regex
            .Replace(rawPhaseKey.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "_")
            .Trim('_');
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            return false;
        }

        if (_manifest.Phases.Any(p => p.Key.Equals(normalizedKey, StringComparison.OrdinalIgnoreCase)))
        {
            _toastService.Show(
                _loc.GetString("Studio_AddPhaseDialogTitle"),
                string.Format(_loc.GetString("Studio_AddPhaseExistsError"), normalizedKey),
                ToastSeverity.Warning);
            return false;
        }

        string updatedManifestJson;
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(_activePack.ManifestJson)?.AsObject();
            if (node is null) return false;

            var phasesArr = node["phases"]?.AsArray() ?? [];
            phasesArr.Add(normalizedKey);
            node["phases"] = phasesArr;
            updatedManifestJson = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            FatalError = AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: ex.Message);
            return false;
        }

        var hash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(updatedManifestJson.Replace("\r\n", "\n", StringComparison.Ordinal))))
            .ToLowerInvariant();

        var res = await _repo.UpdatePackManifestAsync(_activePack.Id, updatedManifestJson, hash);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return false;
        }

        _activePack = _activePack with
        {
            ManifestJson = updatedManifestJson,
            ManifestHash = hash
        };
        _manifest = KnowledgePackManifest.Parse(updatedManifestJson);

        await ExecuteCompileAsync(Interlocked.Increment(ref _compileSequenceId), BuildCurrentProjectConfig(), _pageCts?.Token ?? CancellationToken.None);
        for (var i = 0; i < Phases.Count; i++)
        {
            if (Phases[i].PhaseKey.Equals(normalizedKey, StringComparison.OrdinalIgnoreCase))
            {
                SelectPhase(i);
                break;
            }
        }

        _toastService.Show(
            _loc.GetString("Studio_Title"),
            string.Format(_loc.GetString("Studio_AddPhaseAddedToast"), normalizedKey),
            ToastSeverity.Success);
        return true;
    }

    public async Task<bool> AddCustomPromptBlockAsync(
        string title,
        string slug,
        string phaseKey,
        string platformKey,
        string contentMd)
    {
        if (_activePack is null) return false;

        var normalized = contentMd.Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
        var block = new PromptBlock(
            Id: $"blk_custom_{Guid.NewGuid():N}"[..18],
            PackId: _activePack.Id,
            Slug: slug.Trim(),
            PhaseKey: phaseKey,
            PlatformKey: platformKey,
            Category: "custom",
            Title: title.Trim(),
            ContentMd: normalized,
            ContentHash: hash,
            Version: 1,
            IsActive: true,
            UpdatedAt: DateTimeOffset.UtcNow.ToString("O"));

        var res = await _repo.UpsertPromptBlockAsync(block);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return false;
        }

        // Recompile immediately and jump to the target phase so the user sees the new prompt right away
        await ExecuteCompileAsync(Interlocked.Increment(ref _compileSequenceId), BuildCurrentProjectConfig(), _pageCts?.Token ?? CancellationToken.None);
        for (var i = 0; i < Phases.Count; i++)
        {
            if (Phases[i].PhaseKey.Equals(phaseKey, StringComparison.OrdinalIgnoreCase))
            {
                SelectPhase(i);
                break;
            }
        }

        _toastService.Show(
            _loc.GetString("Studio_Title"),
            string.Format(_loc.GetString("PromptDialog_AddedToast"), block.Title, phaseKey),
            ToastSeverity.Success);
        return true;
    }

    public void SelectPhase(int index)
    {
        if (index < 0 || index >= Phases.Count)
        {
            return;
        }

        ActivePhaseIndex = index;
        var phase = Phases[index];
        ActivePhaseMarkdown = phase.MarkdownContent;
        ActivePhaseTokens = phase.TokenCount;
        PreviewContentUpdated?.Invoke(this, ActivePhaseMarkdown);
    }

    public void SetTokenizerEncoding(TokenizerEncoding encoding)
    {
        if (SelectedEncoding == encoding)
        {
            return;
        }

        SelectedEncoding = encoding;
        ScheduleDebouncedCompile(debounceMs: 10);
    }

    public async Task CreateDefaultProjectAsync()
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var id = $"proj_{Guid.NewGuid():N}"[..16];
        var cfg = new ProjectConfig
        {
            ProjectName = "PromptForge Workspace",
            Platform = "DESKTOP_NATIVE",
            Stack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED"
        };
        var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var rec = new ProjectRecord(id, cfg.ProjectName, null, 1, json, 1, now, now);
        var saved = await _repo.UpsertProjectAsync(rec);
        if (saved.IsSuccess && saved.Value is not null)
        {
            _appState.SetActiveProject(saved.Value.Id, saved.Value.Name);
            await LoadWorkspaceAsync(_pageCts?.Token ?? CancellationToken.None);
        }
    }

    public async Task<bool> SaveSnapshotAsync()
    {
        if (_currentProject is null || LatestBundle is null || _activePack is null)
        {
            return false;
        }

        IsSavingSnapshot = true;
        try
        {
            var cfg = BuildCurrentProjectConfig();
            var cfgJson = JsonSerializer.Serialize(cfg, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            var updatedProj = _currentProject with
            {
                Name = string.IsNullOrWhiteSpace(cfg.ProjectName) ? _currentProject.Name : cfg.ProjectName,
                ConfigJson = cfgJson
            };

            var projRes = await _repo.UpsertProjectAsync(updatedProj, expectedVersion: _currentProject.Version);
            if (!projRes.IsSuccess || projRes.Value is null)
            {
                FatalError = projRes.Error;
                return false;
            }

            _currentProject = projRes.Value;
            _appState.SetActiveProject(_currentProject.Id, _currentProject.Name);

            var checklist = LatestBundle.Phases.Select(p => new PhaseChecklistItem(
                $"chk_{p.PhaseKey}",
                p.PhaseKey,
                $"Verify {p.PhaseKey} deliverables ({p.BlockIds.Count} blocks)",
                false)).ToList();

            var run = new CompiledRunRecord(
                Id: $"run_{Guid.NewGuid():N}"[..16],
                ProjectId: _currentProject.Id,
                PackVersion: _activePack.PackVersion,
                PhasesSnapshotJson: JsonSerializer.Serialize(LatestBundle.Phases),
                LintReportJson: JsonSerializer.Serialize(LatestLintReport ?? new LintReport(true, [])),
                PhaseChecklistJson: JsonSerializer.Serialize(checklist),
                CreatedAt: DateTimeOffset.UtcNow.ToString("O"));

            var runRes = await _repo.SaveCompiledRunAsync(run);
            if (!runRes.IsSuccess)
            {
                FatalError = runRes.Error;
                return false;
            }

            _savedWizardValues = new Dictionary<string, string>(_wizardValues, StringComparer.OrdinalIgnoreCase);
            HasUnsavedChanges = false;
            _toastService.Show(_loc.GetString("Studio_Title"), _loc.GetString("Studio_SnapshotSavedToast"), ToastSeverity.Success);
            return true;
        }
        finally
        {
            IsSavingSnapshot = false;
        }
    }

    public ProjectConfig BuildCurrentProjectConfig()
    {
        var platform = GetWizardValue("platform", "DESKTOP_NATIVE");
        var stack = GetWizardValue("stack", StackPresetDefaults.GetDefaultStackForPlatform(platform));
        var infraMode = GetWizardValue("infraMode", StackPresetDefaults.GetDefaultInfraModeForPlatform(platform));
        var cleanVars = _wizardValues
            .Where(kv => !CanonicalAliasKeys.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        return new ProjectConfig
        {
            SchemaVersion = 1,
            ProjectName = GetWizardValue("projectName", _currentProject?.Name ?? "PromptForge App"),
            Platform = platform,
            Stack = stack,
            InfraMode = infraMode,
            DesktopTopology = platform.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase) ? infraMode : "CLIENT_SERVER",
            DesktopStack = platform.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase) ? stack : null,
            WebStack = platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase) ? stack : null,
            Variables = cleanVars
        };
    }

    private async Task LoadWorkspaceAsync(CancellationToken ct)
    {
        IsLoading = true;
        FatalError = null;
        IsEmpty = false;

        try
        {
            var packRes = await _repo.GetActivePackAsync(ct);
            if (!packRes.IsSuccess || packRes.Value is null)
            {
                FatalError = packRes.Error ?? AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: "No active Knowledge Pack.");
                return;
            }

            _activePack = packRes.Value;
            _manifest = KnowledgePackManifest.Parse(_activePack.ManifestJson);

            var radarRes = await _repo.GetTechRadarItemsAsync(ct);
            RadarItems.Clear();
            if (radarRes.IsSuccess && radarRes.Value is not null)
            {
                foreach (var item in radarRes.Value)
                {
                    RadarItems.Add(item);
                }
            }

            var projectsRes = await _repo.GetProjectsAsync(ct);
            if (!projectsRes.IsSuccess)
            {
                FatalError = projectsRes.Error;
                return;
            }

            var projects = projectsRes.Value ?? [];
            if (projects.Count == 0)
            {
                IsEmpty = true;
                return;
            }

            _currentProject = (!string.IsNullOrWhiteSpace(_appState.ActiveProjectId)
                ? projects.FirstOrDefault(p => p.Id == _appState.ActiveProjectId)
                : null) ?? projects[0];

            // Auto-upcast legacy config schema versions
            var configJson = _currentProject.ConfigJson;
            if (_currentProject.ConfigSchemaVersion < 1)
            {
                var up = _upcaster.Upcast(configJson, _currentProject.ConfigSchemaVersion, 1);
                if (up.IsSuccess && up.Value is not null)
                {
                    configJson = up.Value.UpgradedJson;
                }
            }

            var parsed = ProjectConfig.FromJson(configJson);
            _wizardValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in StackPresetDefaults.GetDefaults(parsed.Stack))
            {
                _wizardValues[kv.Key] = kv.Value;
            }

            foreach (var kv in parsed.Variables)
            {
                if (!CanonicalAliasKeys.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    _wizardValues[kv.Key] = kv.Value;
                }
            }

            _wizardValues["projectName"] = string.IsNullOrWhiteSpace(parsed.ProjectName) ? _currentProject.Name : parsed.ProjectName;
            _wizardValues["platform"] = parsed.Platform;
            _wizardValues["stack"] = parsed.Stack;
            _wizardValues["infraMode"] = parsed.InfraMode;

            // Ensure manifest default values exist in baseline so initial render never marks state dirty.
            foreach (var step in _manifest.WizardSteps)
            {
                foreach (var field in step.Fields)
                {
                    if (!_wizardValues.TryGetValue(field.Key, out var existing) || string.IsNullOrWhiteSpace(existing))
                    {
                        var fallback = field.DefaultValue ?? string.Empty;
                        if (!string.IsNullOrEmpty(fallback))
                        {
                            _wizardValues[field.Key] = fallback;
                        }
                    }
                }
            }

            _savedWizardValues = new Dictionary<string, string>(_wizardValues, StringComparer.OrdinalIgnoreCase);
            _appState.SetActiveProject(_currentProject.Id, _currentProject.Name);
            HasUnsavedChanges = false;
            WizardSchemaLoaded?.Invoke(this, EventArgs.Empty);

            var pendingRestore = _appState.ConsumePendingSnapshotRestore();
            if (pendingRestore is not null && string.Equals(pendingRestore.ProjectId, _currentProject.Id, StringComparison.Ordinal))
            {
                TryApplyRestoredSnapshot(pendingRestore);
            }
            else
            {
                await ExecuteCompileAsync(Interlocked.Increment(ref _compileSequenceId), BuildCurrentProjectConfig(), ct);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void TryApplyRestoredSnapshot(CompiledRunRecord run)
    {
        try
        {
            var restoredPhases = JsonSerializer.Deserialize<List<CompiledPhaseOutput>>(run.PhasesSnapshotJson);
            var restoredLint = JsonSerializer.Deserialize<LintReport>(run.LintReportJson) ?? new LintReport(true, []);
            if (restoredPhases is null || restoredPhases.Count == 0)
            {
                _ = ExecuteCompileAsync(Interlocked.Increment(ref _compileSequenceId), BuildCurrentProjectConfig(), _pageCts?.Token ?? CancellationToken.None);
                return;
            }

            var cfg = BuildCurrentProjectConfig();
            var totalTokens = restoredPhases.Sum(p => p.TokenCount);
            LatestBundle = new CompiledPromptBundle(
                _activePack?.Id ?? "pack_core_v1",
                run.PackVersion,
                cfg,
                restoredPhases,
                [],
                totalTokens,
                DateTimeOffset.UtcNow);
            LatestLintReport = restoredLint;
            TotalTokens = totalTokens;
            LastCompileMs = 0;
            FatalError = null;
            IsExportLocked = false;
            ExportLockReason = string.Empty;

            Phases.Clear();
            foreach (var p in restoredPhases) Phases.Add(p);

            LintIssues.Clear();
            foreach (var issue in restoredLint.Issues) LintIssues.Add(issue);

            RuleAlerts.Clear();
            SelectPhase(0);
        }
        catch
        {
            _ = ExecuteCompileAsync(Interlocked.Increment(ref _compileSequenceId), BuildCurrentProjectConfig(), _pageCts?.Token ?? CancellationToken.None);
        }
    }

    private void ScheduleDebouncedCompile(int debounceMs = 180)
    {
        _compileDebounceCts?.Cancel();
        _compileDebounceCts?.Dispose();
        _compileDebounceCts = _pageCts is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(_pageCts.Token)
            : new CancellationTokenSource();

        var localCt = _compileDebounceCts.Token;
        var seqId = Interlocked.Increment(ref _compileSequenceId);
        // Snapshot wizard values on UI thread to avoid cross-thread Dictionary mutation race
        var configSnapshot = BuildCurrentProjectConfig();

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounceMs, localCt);
                await ExecuteCompileAsync(seqId, configSnapshot, localCt);
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer edit
            }
        }, localCt);
    }

    public Task ExecuteCompileAsync(long sequenceId, CancellationToken ct) =>
        ExecuteCompileAsync(sequenceId, BuildCurrentProjectConfig(), ct);

    public async Task ExecuteCompileAsync(long sequenceId, ProjectConfig config, CancellationToken ct)
    {
        if (_activePack is null)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        var compileRes = await _compiler.CompileAsync(config, _activePack.Id, SelectedEncoding, ct);
        if (sequenceId != Volatile.Read(ref _compileSequenceId) || ct.IsCancellationRequested)
        {
            return;
        }

        sw.Stop();
        if (!compileRes.IsSuccess || compileRes.Value is null)
        {
            var err = compileRes.Error ?? AppError.Create(ErrorCodes.InternalUnexpected);
            _dispatchToUi(() =>
            {
                if (sequenceId != Volatile.Read(ref _compileSequenceId)) return;
                IsExportLocked = err.Code is ErrorCodes.RuleCycleDetected or ErrorCodes.RuleConflictAmbiguous;
                ExportLockReason = IsExportLocked ? _loc.GetErrorMessage(err) : string.Empty;
                FatalError = err;
            });
            return;
        }

        var bundle = compileRes.Value;
        var lintRes = _linter.Lint(bundle);
        var lintReport = lintRes.IsSuccess && lintRes.Value is not null
            ? lintRes.Value
            : new LintReport(true, []);

        _dispatchToUi(() =>
        {
            if (sequenceId != Volatile.Read(ref _compileSequenceId)) return;
            FatalError = null;
            IsExportLocked = false;
            ExportLockReason = string.Empty;
            LatestBundle = bundle;
            LatestLintReport = lintReport;
            LastCompileMs = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            TotalTokens = bundle.TotalTokens;

            Phases.Clear();
            foreach (var phase in bundle.Phases)
            {
                Phases.Add(phase);
            }

            LintIssues.Clear();
            foreach (var issue in lintReport.Issues)
            {
                LintIssues.Add(issue);
            }

            RuleAlerts.Clear();
            foreach (var warn in bundle.Warnings)
            {
                RuleAlerts.Add($"[WARN] {warn.RuleId}: {warn.ErrorCode ?? warn.TargetBlockId}");
            }

            if (Phases.Count > 0)
            {
                var targetIdx = Math.Clamp(ActivePhaseIndex, 0, Phases.Count - 1);
                SelectPhase(targetIdx);
            }
        });

        _logger.LogDebug("Compiled {PhaseCount} phases in {ElapsedMs}ms (seq={Seq}, tokens={Tokens}).",
            bundle.Phases.Count, LastCompileMs, sequenceId, bundle.TotalTokens);
    }
}
