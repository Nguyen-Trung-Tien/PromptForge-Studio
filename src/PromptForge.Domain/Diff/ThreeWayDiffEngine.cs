using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Domain.Diff;

public static class ThreeWayDiffEngine
{
    public static ThreeWayDiffResult Merge(string baseOld, string packNew, string userOverride)
    {
        var baseLf = MarkdownNormalizer.NormalizeToLf(baseOld);
        var packLf = MarkdownNormalizer.NormalizeToLf(packNew);
        var userLf = MarkdownNormalizer.NormalizeToLf(userOverride);

        if (string.Equals(baseLf, packLf, StringComparison.Ordinal) &&
            string.Equals(baseLf, userLf, StringComparison.Ordinal))
        {
            return new ThreeWayDiffResult(ThreeWayMergeStatus.NoChange, userLf, []);
        }

        if (string.Equals(packLf, userLf, StringComparison.Ordinal))
        {
            return new ThreeWayDiffResult(ThreeWayMergeStatus.CleanAutoMerged, packLf, []);
        }

        if (string.Equals(baseLf, packLf, StringComparison.Ordinal))
        {
            return new ThreeWayDiffResult(ThreeWayMergeStatus.UserOverridePreserved, userLf, []);
        }

        if (string.Equals(baseLf, userLf, StringComparison.Ordinal))
        {
            return new ThreeWayDiffResult(ThreeWayMergeStatus.CleanAutoMerged, packLf, []);
        }

        var baseLines = SplitLines(baseLf);
        var packLines = SplitLines(packLf);
        var userLines = SplitLines(userLf);

        var packRegions = ComputeChangeRegions(baseLines, packLines);
        var userRegions = ComputeChangeRegions(baseLines, userLines);

        // Merge disjoint change regions on base line coordinates
        var merged = new List<string>();
        var conflicts = new List<ThreeWayConflictHunk>();

        var baseIdx = 0;
        var pi = 0;
        var ui = 0;

        while (pi < packRegions.Count || ui < userRegions.Count)
        {
            var hasP = pi < packRegions.Count;
            var hasU = ui < userRegions.Count;

            if (hasP && (!hasU || packRegions[pi].BaseEnd <= userRegions[ui].BaseStart &&
                         !(packRegions[pi].BaseStart == userRegions[ui].BaseStart &&
                           packRegions[pi].BaseEnd == userRegions[ui].BaseEnd)))
            {
                var p = packRegions[pi++];
                AppendSlice(merged, baseLines, baseIdx, p.BaseStart);
                merged.AddRange(p.ReplacementLines);
                baseIdx = p.BaseEnd;
            }
            else if (hasU && (!hasP || userRegions[ui].BaseEnd <= packRegions[pi].BaseStart &&
                              !(packRegions[pi].BaseStart == userRegions[ui].BaseStart &&
                                packRegions[pi].BaseEnd == userRegions[ui].BaseEnd)))
            {
                var u = userRegions[ui++];
                AppendSlice(merged, baseLines, baseIdx, u.BaseStart);
                merged.AddRange(u.ReplacementLines);
                baseIdx = u.BaseEnd;
            }
            else
            {
                // Overlapping edits on base lines: check if identical
                var p = packRegions[pi];
                var u = userRegions[ui];

                if (p.BaseStart == u.BaseStart &&
                    p.BaseEnd == u.BaseEnd &&
                    p.ReplacementLines.SequenceEqual(u.ReplacementLines, StringComparer.Ordinal))
                {
                    AppendSlice(merged, baseLines, baseIdx, p.BaseStart);
                    merged.AddRange(p.ReplacementLines);
                    baseIdx = p.BaseEnd;
                    pi++;
                    ui++;
                    continue;
                }

                // Expand conflict window across all transitively overlapping regions
                var conflictStart = Math.Min(p.BaseStart, u.BaseStart);
                var conflictEnd = Math.Max(p.BaseEnd, u.BaseEnd);
                var pGroup = new List<ChangeRegion> { p };
                var uGroup = new List<ChangeRegion> { u };
                pi++;
                ui++;

                var expanded = true;
                while (expanded)
                {
                    expanded = false;
                    while (pi < packRegions.Count && packRegions[pi].BaseStart < conflictEnd)
                    {
                        conflictEnd = Math.Max(conflictEnd, packRegions[pi].BaseEnd);
                        pGroup.Add(packRegions[pi++]);
                        expanded = true;
                    }

                    while (ui < userRegions.Count && userRegions[ui].BaseStart < conflictEnd)
                    {
                        conflictEnd = Math.Max(conflictEnd, userRegions[ui].BaseEnd);
                        uGroup.Add(userRegions[ui++]);
                        expanded = true;
                    }
                }

                var baseSegment = SliceLines(baseLines, conflictStart, conflictEnd);
                var packSegment = ReconstructSegment(baseLines, conflictStart, conflictEnd, pGroup);
                var userSegment = ReconstructSegment(baseLines, conflictStart, conflictEnd, uGroup);

                conflicts.Add(new ThreeWayConflictHunk(
                    conflictStart + 1,
                    Math.Max(conflictStart + 1, conflictEnd),
                    string.Join('\n', baseSegment),
                    string.Join('\n', packSegment),
                    string.Join('\n', userSegment)));

                baseIdx = conflictEnd;
            }
        }

        if (conflicts.Count > 0)
        {
            return new ThreeWayDiffResult(ThreeWayMergeStatus.ConflictDetected, null, conflicts);
        }

        AppendSlice(merged, baseLines, baseIdx, baseLines.Length);
        return new ThreeWayDiffResult(ThreeWayMergeStatus.CleanAutoMerged, string.Join('\n', merged), []);
    }

    private static string[] SplitLines(string text) =>
        text.Length == 0 ? [] : text.Split('\n');

    private static void AppendSlice(List<string> target, string[] source, int start, int end)
    {
        for (var i = start; i < end && i < source.Length; i++)
        {
            target.Add(source[i]);
        }
    }

    private static List<string> SliceLines(string[] source, int start, int end)
    {
        var list = new List<string>(Math.Max(0, end - start));
        AppendSlice(list, source, start, end);
        return list;
    }

    private static List<string> ReconstructSegment(
        string[] baseLines,
        int windowStart,
        int windowEnd,
        List<ChangeRegion> regions)
    {
        var output = new List<string>();
        var cursor = windowStart;
        foreach (var r in regions)
        {
            AppendSlice(output, baseLines, cursor, r.BaseStart);
            output.AddRange(r.ReplacementLines);
            cursor = r.BaseEnd;
        }

        AppendSlice(output, baseLines, cursor, windowEnd);
        return output;
    }

    private sealed record ChangeRegion(int BaseStart, int BaseEnd, List<string> ReplacementLines);

    private static List<ChangeRegion> ComputeChangeRegions(string[] a, string[] b)
    {
        // Standard LCS dynamic programming table on lines
        var m = a.Length;
        var n = b.Length;
        var dp = new int[m + 1, n + 1];

        for (var i = m - 1; i >= 0; i--)
        {
            for (var j = n - 1; j >= 0; j--)
            {
                if (string.Equals(a[i], b[j], StringComparison.Ordinal))
                {
                    dp[i, j] = dp[i + 1, j + 1] + 1;
                }
                else
                {
                    dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }
        }

        // Extract matched pairs (ai, bj)
        var matches = new List<(int A, int B)>();
        var x = 0;
        var y = 0;
        while (x < m && y < n)
        {
            if (string.Equals(a[x], b[y], StringComparison.Ordinal))
            {
                matches.Add((x, y));
                x++;
                y++;
            }
            else if (dp[x + 1, y] >= dp[x, y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        matches.Add((m, n));

        var regions = new List<ChangeRegion>();
        var prevA = 0;
        var prevB = 0;

        foreach (var (ma, mb) in matches)
        {
            if (ma > prevA || mb > prevB)
            {
                var replacement = new List<string>(mb - prevB);
                for (var k = prevB; k < mb; k++)
                {
                    replacement.Add(b[k]);
                }

                regions.Add(new ChangeRegion(prevA, ma, replacement));
            }

            prevA = ma + 1;
            prevB = mb + 1;
        }

        return regions;
    }
}
