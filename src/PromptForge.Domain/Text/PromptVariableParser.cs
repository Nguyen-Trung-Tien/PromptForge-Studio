using System.Text.RegularExpressions;
using PromptForge.Domain.Models;

namespace PromptForge.Domain.Text;

public static partial class PromptVariableParser
{
    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex VariableRegex();

    public static IReadOnlyList<string> ExtractVariables(string? content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return Array.Empty<string>();
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        foreach (Match match in VariableRegex().Matches(content))
        {
            var key = match.Groups[1].Value;
            if (seen.Add(key))
            {
                ordered.Add(key);
            }
        }

        return ordered;
    }

    public static PromptRenderResult Render(
        string? content,
        IReadOnlyDictionary<string, string>? values)
    {
        var source = content ?? string.Empty;
        var variables = ExtractVariables(source);
        var unresolved = new List<string>();
        var unresolvedSet = new HashSet<string>(StringComparer.Ordinal);

        var rendered = VariableRegex().Replace(source, match =>
        {
            var key = match.Groups[1].Value;
            if (values is not null &&
                values.TryGetValue(key, out var val) &&
                !string.IsNullOrEmpty(val))
            {
                return val;
            }

            if (unresolvedSet.Add(key))
            {
                unresolved.Add(key);
            }

            return match.Value;
        });

        return new PromptRenderResult(rendered, variables, unresolved);
    }

    public static string Slugify(string input, string fallback = "item")
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return fallback;
        }

        var lower = input.Trim().ToLowerInvariant();
        var chars = new List<char>(lower.Length);
        var lastWasDash = false;

        foreach (var ch in lower)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                chars.Add(ch);
                lastWasDash = false;
            }
            else if (!lastWasDash && chars.Count > 0)
            {
                chars.Add('-');
                lastWasDash = true;
            }
        }

        var slug = new string(chars.ToArray()).Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? fallback : slug;
    }
}
