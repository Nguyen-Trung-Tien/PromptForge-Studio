using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.Domain.Rules;

public sealed class DeterministicRuleEngine
{
    private readonly IGraphValidator _graphValidator;

    public DeterministicRuleEngine(IGraphValidator? graphValidator = null)
    {
        _graphValidator = graphValidator ?? new GraphValidator();
    }

    public Result<(RuleEvaluationResult Evaluation, DryRunTrace Trace), AppError> Solve(
        ProjectConfig config,
        IReadOnlyList<PromptBlock> allBlocks,
        IReadOnlyList<LogicRule> rules,
        IReadOnlyDictionary<string, int>? sortOrders = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(allBlocks);
        ArgumentNullException.ThrowIfNull(rules);

        var activeRules = rules
            .Where(r => r.IsActive)
            .OrderByDescending(r => r.Priority)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();

        // 1. Validate dependency DAG before evaluating
        var topoResult = _graphValidator.ValidateAndTopoSort(activeRules);
        if (topoResult.IsFailure)
        {
            return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(topoResult.Error!);
        }

        var topoRank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < topoResult.Value!.Count; i++)
        {
            topoRank[topoResult.Value[i]] = i;
        }

        // 2. Evaluate rules against config
        var matchedRules = new List<LogicRule>();
        var matchedTraces = new List<RuleTraceEntry>();
        var skippedTraces = new List<RuleTraceEntry>();

        foreach (var rule in activeRules)
        {
            var eval = JsonAstEvaluator.Evaluate(rule.IfExprJson, config);
            if (eval.IsFailure)
            {
                return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(eval.Error!);
            }

            if (eval.Value)
            {
                matchedRules.Add(rule);
                matchedTraces.Add(new RuleTraceEntry(
                    rule.Id,
                    rule.Priority,
                    rule.ActionType,
                    rule.TargetBlockId,
                    Matched: true,
                    Reason: $"Matched {rule.ActionType} (priority={rule.Priority})"));
            }
            else
            {
                skippedTraces.Add(new RuleTraceEntry(
                    rule.Id,
                    rule.Priority,
                    rule.ActionType,
                    rule.TargetBlockId,
                    Matched: false,
                    Reason: "Condition evaluated to false"));
            }
        }

        // 3. Conflict resolution per target_block_id (Fail-fast on equal-priority REQUIRE vs EXCLUDE)
        var warnings = new List<RuleWarning>();
        var requiredBlockIds = new HashSet<string>(StringComparer.Ordinal);
        var excludedBlockIds = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var group in matchedRules.GroupBy(r => r.TargetBlockId, StringComparer.Ordinal))
        {
            foreach (var warn in group.Where(r => r.ActionType.Equals("WARN", StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add(new RuleWarning(warn.Id, warn.TargetBlockId, warn.ErrorCode));
            }

            var decisionRules = group
                .Where(r => r.ActionType.Equals("REQUIRE", StringComparison.OrdinalIgnoreCase) ||
                            r.ActionType.Equals("EXCLUDE", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.Priority)
                .ToList();

            if (decisionRules.Count == 0)
            {
                continue;
            }

            var topPriority = decisionRules[0].Priority;
            var topTier = decisionRules.Where(r => r.Priority == topPriority).ToList();

            var hasRequire = topTier.Any(r => r.ActionType.Equals("REQUIRE", StringComparison.OrdinalIgnoreCase));
            var hasExclude = topTier.Any(r => r.ActionType.Equals("EXCLUDE", StringComparison.OrdinalIgnoreCase));

            if (hasRequire && hasExclude)
            {
                var conflictingIds = string.Join(", ", topTier.Select(r => r.Id));
                return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.RuleConflictAmbiguous,
                        @params: new Dictionary<string, string>
                        {
                            ["targetBlockId"] = group.Key,
                            ["priority"] = topPriority.ToString(),
                            ["ruleIds"] = conflictingIds
                        },
                        technicalDetail: $"Ambiguous equal-priority REQUIRE vs EXCLUDE conflict on '{group.Key}' at priority {topPriority} ({conflictingIds})."));
            }

            if (hasExclude)
            {
                var winningRule = topTier[0];
                excludedBlockIds[group.Key] = $"Excluded by rule '{winningRule.Id}' (priority={topPriority})";
            }
            else if (hasRequire)
            {
                requiredBlockIds.Add(group.Key);
            }
        }

        // 4. Select candidate blocks: platform-matching active blocks + explicitly required active blocks - excluded blocks
        var selectedCandidates = new List<PromptBlock>();
        var excludedDecisions = new List<BlockDecisionEntry>();

        foreach (var block in allBlocks.Where(b => b.IsActive))
        {
            var matchesPlatform = string.IsNullOrWhiteSpace(config.Platform) ||
                                  block.PlatformKey.Equals(config.Platform, StringComparison.OrdinalIgnoreCase) ||
                                  block.PlatformKey.Equals("ALL", StringComparison.OrdinalIgnoreCase);

            var isRequired = requiredBlockIds.Contains(block.Id);

            if (excludedBlockIds.TryGetValue(block.Id, out var excludeReason))
            {
                excludedDecisions.Add(new BlockDecisionEntry(block.Id, block.Slug, Selected: false, excludeReason, -1));
                continue;
            }

            if (matchesPlatform || isRequired)
            {
                selectedCandidates.Add(block);
            }
            else
            {
                excludedDecisions.Add(new BlockDecisionEntry(
                    block.Id,
                    block.Slug,
                    Selected: false,
                    $"Platform '{block.PlatformKey}' does not match '{config.Platform}'",
                    -1));
            }
        }

        // 5. Topological sort of selected blocks (respecting depends_on_block_id + sort_order + deterministic slug)
        var orderedBlocks = TopologicalSortBlocks(selectedCandidates, activeRules, topoRank, sortOrders);

        var selectedDecisions = orderedBlocks
            .Select((b, idx) => new BlockDecisionEntry(
                b.Id,
                b.Slug,
                Selected: true,
                requiredBlockIds.Contains(b.Id) ? "Required by matched rule" : "Matched active platform",
                idx))
            .ToList();

        var allTraces = matchedTraces.Concat(skippedTraces).ToList();
        var evaluation = new RuleEvaluationResult(
            orderedBlocks,
            excludedBlockIds.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList(),
            warnings,
            allTraces);

        var dryRunTrace = new DryRunTrace(
            matchedTraces,
            skippedTraces,
            selectedDecisions,
            excludedDecisions,
            warnings);

        return Result<(RuleEvaluationResult, DryRunTrace), AppError>.Ok((evaluation, dryRunTrace));
    }

    private static List<PromptBlock> TopologicalSortBlocks(
        List<PromptBlock> candidates,
        List<LogicRule> activeRules,
        Dictionary<string, int> topoRank,
        IReadOnlyDictionary<string, int>? sortOrders)
    {
        var byId = candidates.ToDictionary(b => b.Id, StringComparer.Ordinal);
        var adjacency = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var b in candidates)
        {
            adjacency[b.Id] = new HashSet<string>(StringComparer.Ordinal);
            inDegree[b.Id] = 0;
        }

        foreach (var r in activeRules)
        {
            if (!string.IsNullOrWhiteSpace(r.DependsOnBlockId) &&
                byId.ContainsKey(r.DependsOnBlockId!) &&
                byId.ContainsKey(r.TargetBlockId) &&
                adjacency[r.DependsOnBlockId!].Add(r.TargetBlockId))
            {
                inDegree[r.TargetBlockId]++;
            }
        }

        int GetSortOrder(string id) =>
            sortOrders is not null && sortOrders.TryGetValue(id, out var order) ? order : 0;

        var comparer = Comparer<string>.Create((a, b) =>
        {
            var cmp = GetSortOrder(a).CompareTo(GetSortOrder(b));
            if (cmp != 0)
            {
                return cmp;
            }

            var ra = topoRank.TryGetValue(a, out var va) ? va : int.MaxValue;
            var rb = topoRank.TryGetValue(b, out var vb) ? vb : int.MaxValue;
            cmp = ra.CompareTo(rb);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = string.Compare(byId[a].Slug, byId[b].Slug, StringComparison.Ordinal);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a, b);
        });

        var ready = new SortedSet<string>(comparer);
        foreach (var kv in inDegree)
        {
            if (kv.Value == 0)
            {
                ready.Add(kv.Key);
            }
        }

        var result = new List<PromptBlock>(candidates.Count);
        while (ready.Count > 0)
        {
            var nextId = ready.Min!;
            ready.Remove(nextId);
            result.Add(byId[nextId]);

            foreach (var dependent in adjacency[nextId])
            {
                inDegree[dependent]--;
                if (inDegree[dependent] == 0)
                {
                    ready.Add(dependent);
                }
            }
        }

        return result;
    }
}
