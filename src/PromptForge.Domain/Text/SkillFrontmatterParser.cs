using System.Text;

namespace PromptForge.Domain.Text;

public sealed record SkillFrontmatter(string? Name, string? Description, string Body);

public static class SkillFrontmatterParser
{
    public static SkillFrontmatter Parse(string? skillMarkdown)
    {
        var normalized = MarkdownNormalizer.NormalizeToLf(skillMarkdown ?? string.Empty);
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            return new SkillFrontmatter(null, null, normalized);
        }

        var endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        if (endIdx < 0)
        {
            if (normalized.EndsWith("\n---", StringComparison.Ordinal))
            {
                endIdx = normalized.Length - 4;
            }
            else
            {
                return new SkillFrontmatter(null, null, normalized);
            }
        }

        var header = normalized.Substring(4, endIdx - 4);
        var bodyStart = endIdx + 5 <= normalized.Length ? endIdx + 5 : normalized.Length;
        var body = normalized[bodyStart..].TrimStart('\n');

        string? name = null;
        string? description = null;

        foreach (var rawLine in header.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
            {
                name = UnquoteYamlScalar(line[5..]);
            }
            else if (line.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
            {
                description = UnquoteYamlScalar(line[12..]);
            }
        }

        return new SkillFrontmatter(name, description, body);
    }

    public static string BuildSkillMarkdown(string name, string description, string body)
    {
        var sb = new StringBuilder();
        sb.Append("---\n");
        sb.Append("name: ").Append(FormatYamlScalar(name)).Append('\n');
        sb.Append("description: ").Append(FormatYamlScalar(description)).Append('\n');
        sb.Append("---\n\n");
        sb.Append(MarkdownNormalizer.NormalizeToLf(body ?? string.Empty).TrimStart('\n'));
        if (!sb.ToString().EndsWith('\n'))
        {
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static string UnquoteYamlScalar(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 &&
            ((trimmed.StartsWith('"') && trimmed.EndsWith('"')) ||
             (trimmed.StartsWith('\'') && trimmed.EndsWith('\''))))
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }

    private static string FormatYamlScalar(string value)
    {
        var clean = (value ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        if (clean.Contains(':', StringComparison.Ordinal) || clean.Contains('#', StringComparison.Ordinal) || clean.Contains('"', StringComparison.Ordinal))
        {
            return "\"" + clean.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        }

        return clean;
    }
}
