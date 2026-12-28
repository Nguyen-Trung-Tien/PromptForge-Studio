using System.Text;
using System.Text.RegularExpressions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Application.Compilation;

public sealed partial class PromptCompilerService : IPromptCompilerService
{
    private readonly IKnowledgeRepository _repository;
    private readonly IRuleEngineService _ruleEngine;
    private readonly ITemplateValidator _templateValidator;
    private readonly ITokenCounterService _tokenCounter;

    [GeneratedRegex(@"\{\{([a-z][a-z0-9_]*)\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex VariablePlaceholderRegex();

    public PromptCompilerService(
        IKnowledgeRepository repository,
        IRuleEngineService ruleEngine,
        ITemplateValidator templateValidator,
        ITokenCounterService tokenCounter)
    {
        _repository = repository;
        _ruleEngine = ruleEngine;
        _templateValidator = templateValidator;
        _tokenCounter = tokenCounter;
    }

    public async Task<Result<CompiledPromptBundle, AppError>> CompileAsync(
        ProjectConfig config,
        string packId,
        TokenizerEncoding encoding = TokenizerEncoding.O200kBase,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        var packResult = await _repository.GetPackByIdAsync(packId, ct).ConfigureAwait(false);
        if (packResult.IsFailure)
        {
            return Result<CompiledPromptBundle, AppError>.Fail(packResult.Error!);
        }

        if (packResult.Value is null)
        {
            return Result<CompiledPromptBundle, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationFailed, technicalDetail: $"Knowledge pack '{packId}' not found."));
        }

        KnowledgePackManifest manifest;
        try
        {
            manifest = KnowledgePackManifest.Parse(packResult.Value.ManifestJson);
        }
        catch (Exception ex)
        {
            return Result<CompiledPromptBundle, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: $"Invalid manifest JSON: {ex.Message}"));
        }

        var evalResult = await _ruleEngine.EvaluateAsync(config, packId, ct).ConfigureAwait(false);
        if (evalResult.IsFailure)
        {
            return Result<CompiledPromptBundle, AppError>.Fail(evalResult.Error!);
        }

        var overridesResult = await _repository.GetOverridesAsync(packId, ct).ConfigureAwait(false);
        if (overridesResult.IsFailure)
        {
            return Result<CompiledPromptBundle, AppError>.Fail(overridesResult.Error!);
        }

        return CompileInMemory(
            config,
            manifest,
            evalResult.Value!.OrderedBlocks,
            overridesResult.Value!,
            evalResult.Value.Warnings,
            encoding);
    }

    public Result<CompiledPromptBundle, AppError> CompileInMemory(
        ProjectConfig config,
        KnowledgePackManifest manifest,
        IReadOnlyList<PromptBlock> orderedBlocks,
        IReadOnlyDictionary<string, UserBlockOverride> overrides,
        IReadOnlyList<RuleWarning>? warnings = null,
        TokenizerEncoding encoding = TokenizerEncoding.O200kBase)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(orderedBlocks);
        ArgumentNullException.ThrowIfNull(overrides);

        // 1. Resolve 2-Layer Merge (Base Layer + User Override Layer) and validate strict template syntax
        var resolvedBlocks = new List<ResolvedPromptBlock>(orderedBlocks.Count);
        for (var i = 0; i < orderedBlocks.Count; i++)
        {
            var block = orderedBlocks[i];
            var isOverridden = overrides.TryGetValue(block.Id, out var userOverride);
            var rawContent = isOverridden ? userOverride!.OverrideContentMd : block.ContentMd;
            var normalized = MarkdownNormalizer.NormalizeToLf(rawContent);

            var validation = _templateValidator.Validate(normalized, block.Slug);
            if (validation.IsFailure)
            {
                return Result<CompiledPromptBundle, AppError>.Fail(validation.Error!);
            }

            resolvedBlocks.Add(new ResolvedPromptBlock(block, normalized, isOverridden, i));
        }

        // 2. Single-pass variable substitution
        var lookup = config.ToLookupDictionary();
        var substitutedByPhase = new Dictionary<string, List<(ResolvedPromptBlock Block, string CompiledText)>>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var resolved in resolvedBlocks)
        {
            string compiledText;
            try
            {
                compiledText = VariablePlaceholderRegex().Replace(resolved.EffectiveContentMd, match =>
                {
                    var varName = match.Groups[1].Value;
                    return lookup.TryGetValue(varName, out var val) && !string.IsNullOrEmpty(val)
                        ? val
                        : match.Value; // Leave unresolved for CrossPhaseContractLinter
                });
            }
            catch (RegexMatchTimeoutException ex)
            {
                return Result<CompiledPromptBundle, AppError>.Fail(
                    AppError.Create(ErrorCodes.InternalError, technicalDetail: $"Variable substitution regex timeout: {ex.Message}"));
            }

            if (!substitutedByPhase.TryGetValue(resolved.BaseBlock.PhaseKey, out var phaseList))
            {
                phaseList = [];
                substitutedByPhase[resolved.BaseBlock.PhaseKey] = phaseList;
            }

            phaseList.Add((resolved, compiledText));
        }

        // 3. Group dynamically by manifest.Phases (never hardcoded to 5 phases)
        var dynamicPhases = manifest.Phases.Count > 0
            ? manifest.Phases.OrderBy(p => p.Order).ToList()
            : substitutedByPhase.Keys
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .Select((k, idx) => new ManifestPhase(k, idx, k))
                .ToList();

        var phaseOutputs = new List<CompiledPhaseOutput>(dynamicPhases.Count);
        var totalTokens = 0;

        foreach (var phase in dynamicPhases)
        {
            substitutedByPhase.TryGetValue(phase.Key, out var items);
            items ??= [];

            var sb = new StringBuilder();
            var blockIds = new List<string>(items.Count);
            var overriddenIds = new List<string>();

            for (var i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append("\n\n");
                }

                sb.Append(items[i].CompiledText.TrimEnd('\n'));
                blockIds.Add(items[i].Block.BaseBlock.Id);
                if (items[i].Block.IsOverridden)
                {
                    overriddenIds.Add(items[i].Block.BaseBlock.Id);
                }
            }

            var phaseMarkdown = MarkdownNormalizer.NormalizeToLf(sb.ToString());
            var tokenCount = _tokenCounter.CountTokens(phaseMarkdown, encoding).TokenCount;
            totalTokens += tokenCount;

            phaseOutputs.Add(new CompiledPhaseOutput(
                phase.Key,
                phase.LabelKey,
                phase.Order,
                phaseMarkdown,
                blockIds,
                overriddenIds,
                tokenCount));
        }

        var bundle = new CompiledPromptBundle(
            manifest.PackId,
            manifest.PackVersion,
            config,
            phaseOutputs,
            warnings ?? [],
            totalTokens,
            DateTimeOffset.UtcNow);

        return Result<CompiledPromptBundle, AppError>.Ok(bundle);
    }
}
