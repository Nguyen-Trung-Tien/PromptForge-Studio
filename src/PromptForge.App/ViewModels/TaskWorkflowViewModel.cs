using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.App.ViewModels;

public sealed record SelectableRuleRef(AgentRuleItem Rule, bool IsSelected);
public sealed record SelectableSkillRef(SkillItem Skill, bool IsSelected);

public sealed partial class TaskWorkflowViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ILibraryRepository _repo;
    private readonly ITokenCounterService _tokenizer;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;

    private CancellationTokenSource? _pageCts;
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial AppError? Error { get; set; }
    [ObservableProperty] public partial string TaskTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string TaskType { get; set; } = TaskWorkflowTypes.Feature;
    [ObservableProperty] public partial string TargetScope { get; set; } = string.Empty;
    [ObservableProperty] public partial string Constraints { get; set; } = string.Empty;
    [ObservableProperty] public partial string AcceptanceCriteria { get; set; } = string.Empty;
    [ObservableProperty] public partial string CompiledMarkdown { get; set; } = string.Empty;
    [ObservableProperty] public partial int TokenCount { get; set; }
    [ObservableProperty] public partial int ActiveStepsCount { get; set; }
    [ObservableProperty] public partial int SelectedRulesCount { get; set; }
    [ObservableProperty] public partial int SelectedSkillsCount { get; set; }

    public ObservableCollection<SelectableRuleRef> AvailableRules { get; } = [];
    public ObservableCollection<SelectableSkillRef> AvailableSkills { get; } = [];
    public ObservableCollection<TaskWorkflowStep> Steps { get; } = [];

    public event EventHandler? AssetsLoaded;
    public event EventHandler? StepsChanged;
    public event EventHandler? CompiledUpdated;

    public TaskWorkflowViewModel(
        ILibraryRepository repo,
        ITokenCounterService tokenizer,
        ILocalizationService loc,
        ToastService toast)
    {
        _repo = repo;
        _tokenizer = tokenizer;
        _loc = loc;
        _toast = toast;

        LoadPreset(TaskWorkflowTypes.Feature, notifyStepsChanged: false);
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadLibraryAssetsAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadLibraryAssetsAsync(ct);

    private async Task LoadLibraryAssetsAsync(CancellationToken ct)
    {
        Error = null;
        var rulesRes = await _repo.SearchRulesAsync(ct: ct);
        var skillsRes = await _repo.SearchSkillsAsync(ct: ct);
        if (rulesRes.IsFailure || skillsRes.IsFailure)
        {
            Error = rulesRes.Error ?? skillsRes.Error;
            return;
        }

        var prevSelectedRules = AvailableRules.Where(x => x.IsSelected).Select(x => x.Rule.Id).ToHashSet(StringComparer.Ordinal);
        var prevSelectedSkills = AvailableSkills.Where(x => x.IsSelected).Select(x => x.Skill.Id).ToHashSet(StringComparer.Ordinal);

        AvailableRules.Clear();
        foreach (var r in rulesRes.Value!)
        {
            var isSel = _hasLoadedOnce ? prevSelectedRules.Contains(r.Id) : true;
            AvailableRules.Add(new SelectableRuleRef(r, isSel));
        }

        AvailableSkills.Clear();
        foreach (var s in skillsRes.Value!)
        {
            var isSel = _hasLoadedOnce && prevSelectedSkills.Contains(s.Id);
            AvailableSkills.Add(new SelectableSkillRef(s, isSel));
        }

        if (!_hasLoadedOnce)
        {
            var isVi = _loc.CurrentLanguage.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(TaskTitle))
            {
                TaskTitle = isVi ? "Triển khai tính năng mới" : "Implement New Feature";
            }

            if (string.IsNullOrWhiteSpace(Constraints))
            {
                Constraints = isVi
                    ? "- Tuân thủ kiến trúc Clean/Hexagonal, không để TODO/placeholder.\n- Giữ 0 Warning, 0 Error và không phá vỡ tính năng hiện có."
                    : "- Follow Clean/Hexagonal architecture, no placeholders or TODOs.\n- Maintain 0 warnings, 0 errors, and backward compatibility.";
            }

            if (string.IsNullOrWhiteSpace(AcceptanceCriteria))
            {
                AcceptanceCriteria = isVi
                    ? "- Build thành công (0 warning, 0 error).\n- Toàn bộ unit/integration test pass 100%."
                    : "- Build succeeds with 0 warnings and 0 errors.\n- All unit and integration tests pass.";
            }

            _hasLoadedOnce = true;
        }

        Recompile();
        AssetsLoaded?.Invoke(this, EventArgs.Empty);
    }

    public void LoadPreset(string taskType, bool notifyStepsChanged = true)
    {
        TaskType = taskType;
        var isVi = _loc.CurrentLanguage.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
        var preset = TaskWorkflowCompiler.CreatePresetSteps(taskType, isVi);

        Steps.Clear();
        foreach (var step in preset)
        {
            Steps.Add(step);
        }

        Recompile();
        if (notifyStepsChanged)
        {
            StepsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateBrief(string title, string scope, string constraints, string acceptance)
    {
        TaskTitle = title;
        TargetScope = scope;
        Constraints = constraints;
        AcceptanceCriteria = acceptance;
        Recompile();
    }

    public void SetRuleSelected(string ruleId, bool isSelected)
    {
        for (var i = 0; i < AvailableRules.Count; i++)
        {
            if (AvailableRules[i].Rule.Id == ruleId)
            {
                AvailableRules[i] = AvailableRules[i] with { IsSelected = isSelected };
                break;
            }
        }

        Recompile();
    }

    public void SetSkillSelected(string skillId, bool isSelected)
    {
        for (var i = 0; i < AvailableSkills.Count; i++)
        {
            if (AvailableSkills[i].Skill.Id == skillId)
            {
                AvailableSkills[i] = AvailableSkills[i] with { IsSelected = isSelected };
                break;
            }
        }

        Recompile();
    }

    public void AddStep()
    {
        var nextOrder = Steps.Count + 1;
        var isVi = _loc.CurrentLanguage.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
        Steps.Add(new TaskWorkflowStep(
            Id: $"step_{Guid.NewGuid():N}",
            Order: nextOrder,
            Title: isVi ? $"Bước {nextOrder}: Công việc mới" : $"Step {nextOrder}: New Step",
            Instruction: isVi ? "Mô tả chi tiết việc AI Agent cần thực hiện ở bước này..." : "Describe what the AI Agent should execute in this step...",
            ExpectedOutput: isVi ? "Kết quả đầu ra cần xác minh." : "Verifiable deliverable for this step.",
            IsEnabled: true));
        Recompile();
        StepsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateStep(string stepId, string title, string instruction, string expectedOutput, bool isEnabled)
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            if (Steps[i].Id == stepId)
            {
                Steps[i] = Steps[i] with
                {
                    Title = title,
                    Instruction = instruction,
                    ExpectedOutput = expectedOutput,
                    IsEnabled = isEnabled
                };
                break;
            }
        }

        Recompile();
    }

    public void MoveStep(string stepId, int delta)
    {
        var idx = -1;
        for (var i = 0; i < Steps.Count; i++)
        {
            if (Steps[i].Id == stepId)
            {
                idx = i;
                break;
            }
        }

        var targetIdx = idx + delta;
        if (idx < 0 || targetIdx < 0 || targetIdx >= Steps.Count)
        {
            return;
        }

        var item = Steps[idx];
        Steps.RemoveAt(idx);
        Steps.Insert(targetIdx, item);
        RenumberSteps();
        Recompile();
        StepsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveStep(string stepId)
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            if (Steps[i].Id == stepId)
            {
                Steps.RemoveAt(i);
                break;
            }
        }

        RenumberSteps();
        Recompile();
        StepsChanged?.Invoke(this, EventArgs.Empty);
    }

    public string CompileSingleStep(TaskWorkflowStep step) =>
        TaskWorkflowCompiler.CompileSingleStepPrompt(BuildSpec(), step);

    public async Task SaveAsPromptAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(CompiledMarkdown))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var title = string.IsNullOrWhiteSpace(TaskTitle)
            ? _loc.GetString("Workflow_DefaultTitle")
            : $"[Agent Task] {TaskTitle.Trim()}";

        var item = new PromptItem(
            Id: $"prm_{Guid.NewGuid():N}",
            Slug: PromptVariableParser.Slugify(title, "agent-task-workflow"),
            Title: title,
            Category: "Agent Workflow",
            Tags: new[] { "agent-task", TaskType.ToLowerInvariant(), "workflow" },
            Description: TargetScope,
            ContentMd: CompiledMarkdown,
            IsFavorite: false,
            Version: 1,
            CreatedAt: now,
            UpdatedAt: now);

        var res = await _repo.UpsertPromptAsync(item, "Generated from Agent Task Workflow", ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        _toast.Show(_loc.GetString("Nav_TaskWorkflow"), _loc.GetString("Workflow_SavedToPromptsToast"), ToastSeverity.Success);
    }

    private void RenumberSteps()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i] = Steps[i] with { Order = i + 1 };
        }
    }

    private TaskWorkflowSpec BuildSpec()
    {
        var rules = AvailableRules
            .Where(x => x.IsSelected)
            .Select(x => x.Rule.RuleKind == AgentRuleKinds.AgentsMd
                ? "AGENTS.md"
                : $".agents/rules/{x.Rule.FileName}")
            .ToList();

        var skills = AvailableSkills
            .Where(x => x.IsSelected)
            .Select(x => $".agents/skills/{x.Skill.Slug}/SKILL.md")
            .ToList();

        return new TaskWorkflowSpec(
            TaskTitle,
            TaskType,
            TargetScope,
            AcceptanceCriteria,
            Constraints,
            rules,
            skills,
            Steps.ToList());
    }

    public void Recompile()
    {
        var spec = BuildSpec();
        CompiledMarkdown = TaskWorkflowCompiler.CompileFullPrompt(spec);
        TokenCount = _tokenizer.CountTokens(CompiledMarkdown, TokenizerEncoding.O200kBase).TokenCount;
        ActiveStepsCount = spec.Steps.Count(s => s.IsEnabled);
        SelectedRulesCount = spec.AttachedRules.Count;
        SelectedSkillsCount = spec.AttachedSkills.Count;
        CompiledUpdated?.Invoke(this, EventArgs.Empty);
    }
}
