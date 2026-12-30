namespace PromptForge.Domain.Models;

public static class TaskWorkflowTypes
{
    public const string Feature = "FEATURE";
    public const string Bugfix = "BUGFIX";
    public const string Refactor = "REFACTOR";
    public const string Audit = "AUDIT";
}

public sealed record TaskWorkflowStep(
    string Id,
    int Order,
    string Title,
    string Instruction,
    string ExpectedOutput,
    bool IsEnabled = true);

public sealed record TaskWorkflowSpec(
    string TaskTitle,
    string TaskType,
    string TargetScope,
    string AcceptanceCriteria,
    string Constraints,
    IReadOnlyList<string> AttachedRules,
    IReadOnlyList<string> AttachedSkills,
    IReadOnlyList<TaskWorkflowStep> Steps);
