using System.Text;

namespace PromptForge.Domain.Text;

/// <summary>
/// Sanitizes user-entered search terms for SQLite FTS5 MATCH queries so special
/// syntax characters (".NET", "C#", quotes, hyphens, wildcards, operators) never crash FTS5.
/// </summary>
public static class FtsQuerySanitizer
{
    public static string Sanitize(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        var tokens = new List<string>();
        var current = new StringBuilder();

        foreach (var ch in rawQuery.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                FlushToken(current, tokens);
            }
            else if (ch == '"' || ch == '\'' || ch == '*' || ch == '^' || ch == '(' || ch == ')' || ch == ':')
            {
                // Strip FTS5 control operators; treat as token separator so ".NET" or '"quote' never fails
                FlushToken(current, tokens);
            }
            else
            {
                current.Append(ch);
            }
        }

        FlushToken(current, tokens);

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        // Quote every token as an FTS5 phrase literal with prefix matching to safely handle
        // hyphens, dots, pluses, hashes (e.g. ".NET", "C#", "next-auth") and reserved words (AND/OR/NOT).
        return string.Join(" AND ", tokens.Select(t => $"\"{t.Replace("\"", "\"\"", StringComparison.Ordinal)}\"*"));
    }

    private static void FlushToken(StringBuilder current, List<string> tokens)
    {
        if (current.Length == 0)
        {
            return;
        }

        var cleaned = current.ToString().Trim('-', '.', '+', '#', '/', '\\');
        if (cleaned.Length > 0)
        {
            tokens.Add(cleaned);
        }

        current.Clear();
    }
}
