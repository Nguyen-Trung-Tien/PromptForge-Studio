namespace PromptForge.Domain.Text;

public readonly record struct SemVer(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemVer>
{
    public static bool TryParse(string? input, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var buildIdx = trimmed.IndexOf('+');
        if (buildIdx >= 0)
        {
            trimmed = trimmed[..buildIdx];
        }

        string? preRelease = null;
        var dashIdx = trimmed.IndexOf('-');
        if (dashIdx >= 0)
        {
            preRelease = trimmed[(dashIdx + 1)..];
            trimmed = trimmed[..dashIdx];
        }

        var parts = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out var major) || major < 0)
        {
            return false;
        }

        var minor = 0;
        var patch = 0;

        if (parts.Length >= 2 && (!int.TryParse(parts[1], out minor) || minor < 0))
        {
            return false;
        }

        if (parts.Length == 3 && (!int.TryParse(parts[2], out patch) || patch < 0))
        {
            return false;
        }

        version = new SemVer(major, minor, patch, string.IsNullOrWhiteSpace(preRelease) ? null : preRelease);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        if (PreRelease is null && other.PreRelease is null)
        {
            return 0;
        }

        if (PreRelease is null)
        {
            return 1;
        }

        if (other.PreRelease is null)
        {
            return -1;
        }

        return string.Compare(PreRelease, other.PreRelease, StringComparison.OrdinalIgnoreCase);
    }

    public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
    public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
    public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;
    public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;

    public override string ToString() =>
        PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}
