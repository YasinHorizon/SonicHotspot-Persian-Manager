using System.Text.RegularExpressions;

namespace SonicHotspot.Core;

public static partial class VersionUtil
{
    [GeneratedRegex(@"^\s*[vV]?(\d+(?:\.\d+){0,3})")]
    private static partial Regex Leading();

    /// <summary>Parses "v1.2.3-beta+5" / "1.2" / "1" into a System.Version (suffixes ignored).</summary>
    public static bool TryParse(string? s, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(s)) return false;
        var m = Leading().Match(s);
        if (!m.Success) return false;
        var parts = m.Groups[1].Value.Split('.').ToList();
        while (parts.Count < 2) parts.Add("0");
        return Version.TryParse(string.Join('.', parts), out version!);
    }

    public static int Compare(string? a, string? b)
    {
        var okA = TryParse(a, out var va);
        var okB = TryParse(b, out var vb);
        if (!okA && !okB) return 0;
        if (!okA) return -1;
        if (!okB) return 1;
        return va.CompareTo(vb);
    }

    /// <summary>Wildcard match where '*' matches any run of characters. "1.*" matches "1.0.2".</summary>
    public static bool MatchesPattern(string version, string pattern)
    {
        var rx = "^" + Regex.Escape(pattern.Trim()).Replace(@"\*", ".*") + "$";
        return Regex.IsMatch(version.Trim(), rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
