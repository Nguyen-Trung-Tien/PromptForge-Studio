using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;

namespace PromptForge.Domain.Rules;

public interface IGraphValidator
{
    Result<IReadOnlyList<string>, AppError> ValidateAndTopoSort(IReadOnlyList<LogicRule> rules);
}

public sealed class GraphValidator : IGraphValidator
{
    public Result<IReadOnlyList<string>, AppError> ValidateAndTopoSort(IReadOnlyList<LogicRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var adjacency = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var rule in rules)
        {
            if (!rule.IsActive)
            {
                continue;
            }

            AddNode(rule.TargetBlockId, nodes, adjacency, inDegree);

            if (!string.IsNullOrWhiteSpace(rule.DependsOnBlockId))
            {
                var dep = rule.DependsOnBlockId!;
                AddNode(dep, nodes, adjacency, inDegree);

                if (string.Equals(dep, rule.TargetBlockId, StringComparison.Ordinal))
                {
                    return Result<IReadOnlyList<string>, AppError>.Fail(
                        AppError.Create(
                            ErrorCodes.RuleCycleDetected,
                            @params: new Dictionary<string, string>
                            {
                                ["cycleNodes"] = $"{dep} -> {dep}"
                            },
                            technicalDetail: $"Self-cycle detected on block '{dep}'."));
                }

                if (adjacency[dep].Add(rule.TargetBlockId))
                {
                    inDegree[rule.TargetBlockId]++;
                }
            }
        }

        // Kahn's algorithm with deterministic lexicographical ordering
        var ready = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var kv in inDegree)
        {
            if (kv.Value == 0)
            {
                ready.Add(kv.Key);
            }
        }

        var sorted = new List<string>(nodes.Count);
        while (ready.Count > 0)
        {
            var current = ready.Min!;
            ready.Remove(current);
            sorted.Add(current);

            foreach (var neighbor in adjacency[current])
            {
                inDegree[neighbor]--;
                if (inDegree[neighbor] == 0)
                {
                    ready.Add(neighbor);
                }
            }
        }

        if (sorted.Count != nodes.Count)
        {
            var cycleNodes = ExtractCycleNodes(nodes, adjacency);
            return Result<IReadOnlyList<string>, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.RuleCycleDetected,
                    @params: new Dictionary<string, string>
                    {
                        ["cycleNodes"] = string.Join(" -> ", cycleNodes)
                    },
                    technicalDetail: $"Dependency cycle detected: {string.Join(" -> ", cycleNodes)}"));
        }

        return Result<IReadOnlyList<string>, AppError>.Ok(sorted);
    }

    private static void AddNode(
        string node,
        HashSet<string> nodes,
        Dictionary<string, HashSet<string>> adjacency,
        Dictionary<string, int> inDegree)
    {
        if (nodes.Add(node))
        {
            adjacency[node] = new HashSet<string>(StringComparer.Ordinal);
            inDegree[node] = 0;
        }
    }

    private static List<string> ExtractCycleNodes(
        HashSet<string> nodes,
        Dictionary<string, HashSet<string>> adjacency)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=visited
        var path = new List<string>();

        foreach (var start in nodes.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (state.GetValueOrDefault(start) != 0)
            {
                continue;
            }

            if (DfsFindCycle(start, adjacency, state, path, out var cycle))
            {
                return cycle;
            }
        }

        return nodes.OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    private static bool DfsFindCycle(
        string node,
        Dictionary<string, HashSet<string>> adjacency,
        Dictionary<string, int> state,
        List<string> path,
        out List<string> cycle)
    {
        state[node] = 1;
        path.Add(node);

        foreach (var next in adjacency[node].OrderBy(n => n, StringComparer.Ordinal))
        {
            var nextState = state.GetValueOrDefault(next);
            if (nextState == 1)
            {
                var idx = path.IndexOf(next);
                cycle = path.GetRange(idx, path.Count - idx);
                cycle.Add(next);
                return true;
            }

            if (nextState == 0 && DfsFindCycle(next, adjacency, state, path, out cycle))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        state[node] = 2;
        cycle = [];
        return false;
    }
}
