using System.Security.Cryptography;
using System.Text;

namespace PromptForge.Domain.Text;

public static class MarkdownNormalizer
{
    public static string NormalizeToLf(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
    }

    public static string ComputeSha256Lf(string? text)
    {
        var normalized = NormalizeToLf(text);
        var bytes = Encoding.UTF8.GetBytes(normalized);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
