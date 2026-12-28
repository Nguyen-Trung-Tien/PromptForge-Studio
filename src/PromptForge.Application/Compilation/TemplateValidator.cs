using System.Text.RegularExpressions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Text;

namespace PromptForge.Application.Compilation;

public sealed partial class TemplateValidator : ITemplateValidator
{
    [GeneratedRegex(
        @"(\{%|\{\{#if\b|\{\{/if\b|\{\{#each\b|\{\{/each\b|@if\s*\(|@foreach\s*\(|<%)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 500)]
    private static partial Regex ForbiddenLogicRegex();

    public Result<Unit, AppError> Validate(string contentMd, string blockSlug)
    {
        var normalized = MarkdownNormalizer.NormalizeToLf(contentMd);
        try
        {
            var match = ForbiddenLogicRegex().Match(normalized);
            if (match.Success)
            {
                var lineNumber = CountLinesUpTo(normalized, match.Index);
                return Result<Unit, AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.TemplateLogicForbidden,
                        @params: new Dictionary<string, string>
                        {
                            ["blockSlug"] = blockSlug,
                            ["lineNumber"] = lineNumber.ToString(),
                            ["token"] = match.Value
                        },
                        technicalDetail: $"Forbidden template logic '{match.Value}' in block '{blockSlug}' at line {lineNumber}."));
            }

            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (RegexMatchTimeoutException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.TemplateLogicForbidden,
                    @params: new Dictionary<string, string> { ["blockSlug"] = blockSlug },
                    technicalDetail: $"Regex timeout while validating block '{blockSlug}': {ex.Message}"));
        }
    }

    private static int CountLinesUpTo(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }
}
