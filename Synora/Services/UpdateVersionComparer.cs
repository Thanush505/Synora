using System.Text.RegularExpressions;

namespace Synora.Services;

/// <summary>
/// Strict semantic and 4-part MSIX version parser/comparer (e.g., v0.2.1, 0.2.1, 0.2.1.0).
/// Never falls back to lexicographical string comparison.
/// </summary>
public static partial class UpdateVersionComparer
{
    [GeneratedRegex(@"^[vV]?(?<maj>\d+)\.(?<min>\d+)\.(?<pat>\d+)(?:\.(?<rev>\d+))?$")]
    private static partial Regex VersionPattern();

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        Match match = VersionPattern().Match(raw.Trim());
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups["maj"].Value, out int major)
            || !int.TryParse(match.Groups["min"].Value, out int minor)
            || !int.TryParse(match.Groups["pat"].Value, out int patch))
        {
            return false;
        }

        int revision = 0;
        if (match.Groups["rev"].Success && !int.TryParse(match.Groups["rev"].Value, out revision))
        {
            return false;
        }

        if (major < 0 || minor < 0 || patch < 0 || revision < 0)
        {
            return false;
        }

        version = new Version(major, minor, patch, revision);
        return true;
    }

    public static bool IsNewerVersion(Version currentInstalled, Version candidate)
    {
        ArgumentNullException.ThrowIfNull(currentInstalled);
        ArgumentNullException.ThrowIfNull(candidate);

        Version normCurrent = NormalizeFourPart(currentInstalled);
        Version normCandidate = NormalizeFourPart(candidate);
        return normCandidate > normCurrent;
    }

    public static bool IsNewerVersion(string? currentInstalledRaw, string? candidateRaw)
    {
        if (!TryParseVersion(currentInstalledRaw, out Version current)
            || !TryParseVersion(candidateRaw, out Version candidate))
        {
            return false;
        }

        return IsNewerVersion(current, candidate);
    }

    public static Version NormalizeFourPart(Version v) =>
        new(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));

    public static string FormatFourPart(Version v)
    {
        Version n = NormalizeFourPart(v);
        return $"{n.Major}.{n.Minor}.{n.Build}.{n.Revision}";
    }
}
