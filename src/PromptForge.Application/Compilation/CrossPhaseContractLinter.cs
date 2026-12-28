using System.Text.RegularExpressions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Application.Compilation;

public sealed partial class CrossPhaseContractLinter : ICrossPhaseContractLinter
{
    [GeneratedRegex(@"\{\{[^\{\}\r\n]+\}\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex UnresolvedVarRegex();

    [GeneratedRegex(@"(\[Điền[^\]]*\]|\[TBD\])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 500)]
    private static partial Regex PlaceholderTodoRegex();

    [GeneratedRegex(@"\b[A-Z][A-Z0-9]+(?:_[A-Z0-9]+){1,}\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex UpperSnakeIdentifierRegex();

    public Result<LintReport, AppError> Lint(CompiledPromptBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var issues = new List<LintIssue>();

        try
        {
            // 1. Scan every phase for unresolved {{...}} or [Điền...] / [TBD]
            foreach (var phase in bundle.Phases)
            {
                var lines = MarkdownNormalizer.NormalizeToLf(phase.MarkdownContent).Split('\n');
                var inLiteralFence = false;

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    var trimmed = line.TrimStart();
                    if (trimmed.StartsWith("```", StringComparison.Ordinal))
                    {
                        if (!inLiteralFence && trimmed.Contains("literal", StringComparison.OrdinalIgnoreCase))
                        {
                            inLiteralFence = true;
                            continue;
                        }

                        if (inLiteralFence)
                        {
                            inLiteralFence = false;
                            continue;
                        }
                    }

                    if (inLiteralFence)
                    {
                        continue;
                    }

                    foreach (Match m in UnresolvedVarRegex().Matches(line))
                    {
                        issues.Add(new LintIssue(
                            ErrorCodes.LintUnresolvedVar,
                            LintSeverity.Error,
                            phase.PhaseKey,
                            i + 1,
                            null,
                            new Dictionary<string, string>
                            {
                                ["phaseKey"] = phase.PhaseKey,
                                ["lineNumber"] = (i + 1).ToString(),
                                ["variable"] = m.Value
                            }));
                    }

                    foreach (Match m in PlaceholderTodoRegex().Matches(line))
                    {
                        issues.Add(new LintIssue(
                            ErrorCodes.LintUnresolvedVar,
                            LintSeverity.Error,
                            phase.PhaseKey,
                            i + 1,
                            null,
                            new Dictionary<string, string>
                            {
                                ["phaseKey"] = phase.PhaseKey,
                                ["lineNumber"] = (i + 1).ToString(),
                                ["variable"] = m.Value
                            }));
                    }
                }
            }

            // 2. Cross-Phase Contract consistency checks against Phase 0 & ProjectConfig
            CheckCrossPhaseConsistency(bundle, issues);
        }
        catch (RegexMatchTimeoutException ex)
        {
            return Result<LintReport, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: $"Linter regex timed out: {ex.Message}"));
        }

        var hasErrors = issues.Any(i => i.Severity == LintSeverity.Error);
        return Result<LintReport, AppError>.Ok(new LintReport(!hasErrors, issues));
    }

    private static void CheckCrossPhaseConsistency(CompiledPromptBundle bundle, List<LintIssue> issues)
    {
        var phase0 = bundle.Phases.FirstOrDefault(p => p.PhaseKey.Equals("phase_0", StringComparison.OrdinalIgnoreCase))
                     ?? bundle.Phases.FirstOrDefault();

        var config = bundle.Config;
        var isDesktopLocalEmbedded =
            config.InfraMode.Equals("LOCAL_EMBEDDED", StringComparison.OrdinalIgnoreCase) ||
            config.DesktopTopology.Equals("LOCAL_EMBEDDED", StringComparison.OrdinalIgnoreCase);

        var isDesktopNative =
            config.Platform.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(config.DesktopStack);

        var isWebFullstack =
            config.Platform.Equals("WEB_FULLSTACK", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(config.WebStack);

        // Collect declared ERROR_CODES from config and Phase 0 (including custom ERR_* codes)
        var declaredErrorCodes = new HashSet<string>(config.DeclaredErrorCodes, StringComparer.Ordinal);
        if (phase0 is not null)
        {
            foreach (Match m in UpperSnakeIdentifierRegex().Matches(phase0.MarkdownContent))
            {
                if (ErrorCodes.All.Contains(m.Value, StringComparer.Ordinal) || LooksLikeErrorCode(m.Value))
                {
                    declaredErrorCodes.Add(m.Value);
                }
            }
        }

        foreach (var phase in bundle.Phases)
        {
            if (phase0 is not null && phase.PhaseKey.Equals(phase0.PhaseKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var content = phase.MarkdownContent;
            if (string.IsNullOrWhiteSpace(content))
            {
                continue;
            }

            var proseContent = StripFencedCodeBlocks(content);

            // Rule A: LOCAL_EMBEDDED desktop topology must not contradict with Docker/PostgreSQL/Client-Server mandates in Phases 1..N
            if (isDesktopLocalEmbedded && isDesktopNative)
            {
                if (ContainsAny(proseContent, "docker-compose", "postgresql", "client_server"))
                {
                    issues.Add(new LintIssue(
                        ErrorCodes.LintCrossPhaseMismatch,
                        LintSeverity.Error,
                        phase.PhaseKey,
                        FindLineNumber(content, "docker-compose", "postgresql", "client_server"),
                        null,
                        new Dictionary<string, string>
                        {
                            ["phaseKey"] = phase.PhaseKey,
                            ["contractKey"] = "INFRA_MODE/DESKTOP_TOPOLOGY",
                            ["expected"] = "LOCAL_EMBEDDED"
                        }));
                }
            }

            // Rule B: WEB_FULLSTACK must not reference WinUI 3 / Desktop Native specifics in Phases 1..N
            if (isWebFullstack && !isDesktopNative && ContainsAny(proseContent, "winui 3", "windowsappsdk", "dpapi"))
            {
                issues.Add(new LintIssue(
                    ErrorCodes.LintCrossPhaseMismatch,
                    LintSeverity.Error,
                    phase.PhaseKey,
                    FindLineNumber(content, "winui 3", "windowsappsdk", "dpapi"),
                    null,
                    new Dictionary<string, string>
                    {
                        ["phaseKey"] = phase.PhaseKey,
                        ["contractKey"] = "WEB_STACK",
                        ["expected"] = config.WebStack ?? config.Stack
                    }));
            }

            // Rule C: DESKTOP_NATIVE with WinUI3 stack must not contradict with Next.js/NestJS in Phases 1..N
            if (isDesktopNative && !isWebFullstack &&
                (config.DesktopStack ?? config.Stack).Contains("WINUI", StringComparison.OrdinalIgnoreCase) &&
                ContainsAny(proseContent, "next.js", "nestjs", "drizzle orm"))
            {
                issues.Add(new LintIssue(
                    ErrorCodes.LintCrossPhaseMismatch,
                    LintSeverity.Error,
                    phase.PhaseKey,
                    FindLineNumber(content, "next.js", "nestjs", "drizzle orm"),
                    null,
                    new Dictionary<string, string>
                    {
                        ["phaseKey"] = phase.PhaseKey,
                        ["contractKey"] = "DESKTOP_STACK",
                        ["expected"] = config.DesktopStack ?? config.Stack
                    }));
            }

            // Rule D: If Phase 0 / Config explicitly locked a set of ERROR_CODES, flag unknown error code references in later phases
            if (declaredErrorCodes.Count > 0)
            {
                foreach (Match m in UpperSnakeIdentifierRegex().Matches(content))
                {
                    var token = m.Value;
                    if (LooksLikeErrorCode(token) && !declaredErrorCodes.Contains(token))
                    {
                        issues.Add(new LintIssue(
                            ErrorCodes.LintCrossPhaseMismatch,
                            LintSeverity.Error,
                            phase.PhaseKey,
                            FindLineNumber(content, token),
                            null,
                            new Dictionary<string, string>
                            {
                                ["phaseKey"] = phase.PhaseKey,
                                ["contractKey"] = "ERROR_CODES",
                                ["unexpectedErrorCode"] = token
                            }));
                    }
                }
            }
        }
    }

    private static bool LooksLikeErrorCode(string token) =>
        token.StartsWith("ERR_", StringComparison.Ordinal) ||
        token.StartsWith("SYNC_", StringComparison.Ordinal) ||
        token.StartsWith("LINT_", StringComparison.Ordinal) ||
        token.StartsWith("RULE_", StringComparison.Ordinal) ||
        token.StartsWith("VAULT_", StringComparison.Ordinal) ||
        token.StartsWith("AI_", StringComparison.Ordinal) ||
        token.StartsWith("IO_", StringComparison.Ordinal) ||
        token.StartsWith("DB_", StringComparison.Ordinal);

    private static string StripFencedCodeBlocks(string content)
    {
        var lines = MarkdownNormalizer.NormalizeToLf(content).Split('\n');
        var sb = new System.Text.StringBuilder(content.Length);
        var inFence = false;
        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                sb.Append('\n');
                continue;
            }

            sb.Append(inFence ? string.Empty : line);
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static bool ContainsAny(string content, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (content.Contains(n, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int FindLineNumber(string content, params string[] needles)
    {
        var lines = MarkdownNormalizer.NormalizeToLf(content).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (ContainsAny(lines[i], needles))
            {
                return i + 1;
            }
        }

        return 1;
    }
}
