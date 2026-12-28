using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;

namespace PromptForge.Application.Rules;

public sealed class RuleEngineService : IRuleEngineService, IDryRunSimulator
{
    private readonly IKnowledgeRepository _repository;
    private readonly DeterministicRuleEngine _engine;

    public RuleEngineService(
        IKnowledgeRepository repository,
        IGraphValidator? graphValidator = null)
    {
        _repository = repository;
        _engine = new DeterministicRuleEngine(graphValidator);
    }

    public async Task<Result<RuleEvaluationResult, AppError>> EvaluateAsync(
        ProjectConfig config,
        string packId,
        CancellationToken ct = default)
    {
        var solved = await SolveInternalAsync(config, packId, ct).ConfigureAwait(false);
        return solved.IsFailure
            ? Result<RuleEvaluationResult, AppError>.Fail(solved.Error!)
            : Result<RuleEvaluationResult, AppError>.Ok(solved.Value.Evaluation);
    }

    public async Task<Result<DryRunTrace, AppError>> SimulateAsync(
        ProjectConfig hypotheticalConfig,
        string packId,
        CancellationToken ct = default)
    {
        var solved = await SolveInternalAsync(hypotheticalConfig, packId, ct).ConfigureAwait(false);
        return solved.IsFailure
            ? Result<DryRunTrace, AppError>.Fail(solved.Error!)
            : Result<DryRunTrace, AppError>.Ok(solved.Value.Trace);
    }

    private async Task<Result<(RuleEvaluationResult Evaluation, DryRunTrace Trace), AppError>> SolveInternalAsync(
        ProjectConfig config,
        string packId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(packId))
        {
            return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "packId is required."));
        }

        var blocksResult = await _repository.GetBlocksAsync(packId, ct).ConfigureAwait(false);
        if (blocksResult.IsFailure)
        {
            return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(blocksResult.Error!);
        }

        var rulesResult = await _repository.GetRulesAsync(packId, ct).ConfigureAwait(false);
        if (rulesResult.IsFailure)
        {
            return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(rulesResult.Error!);
        }

        return _engine.Solve(config, blocksResult.Value!, rulesResult.Value!);
    }
}
