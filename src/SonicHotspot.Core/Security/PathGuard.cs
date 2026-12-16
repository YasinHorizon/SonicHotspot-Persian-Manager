namespace SonicHotspot.Core;

/// <summary>Central place for every path-safety decision. Nothing outside the game folder may ever be touched.</summary>
public static class PathGuard
{
    static readonly char[] InvalidChars = { '<', '>', ':', '"', '|', '?', '*' };
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    static SonicException Unsafe(string path, string why) =>
        new(ErrorCode.UnsafePath, $"مسیر ناامن رد شد ({why}): {path}");

    /// <summary>Validates a relative path and returns it in canonical form (forward slashes).</summary>
    public static string NormalizeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw Unsafe(path ?? "", "خالی");
        var p = path.Replace('\\', '/');
        if (p.StartsWith('/')) throw Unsafe(path, "مسیر مطلق");
        if (p.Length > 240) throw Unsafe(path, "بیش‌ازحد طولانی");
        var segs = p.Split('/');
        foreach (var seg in segs)
        {
            if (seg.Length == 0) throw Unsafe(path, "بخش خالی");
            if (seg is "." or "..") throw Unsafe(path, "پیمایش به پوشه دیگر");
            if (seg.Any(c => c < 32 || InvalidChars.Contains(c))) throw Unsafe(path, "نویسه نامجاز");
            if (seg.EndsWith('.') || seg.EndsWith(' ')) throw Unsafe(path, "پایان نامجاز");
            var stem = seg.Split('.')[0].TrimEnd();
            if (Reserved.Contains(stem)) throw Unsafe(path, "نام رزروشده");
        }
        return string.Join('/', segs);
    }

    public static string ToNative(string normalizedRelative) =>
        normalizedRelative.Replace('/', Path.DirectorySeparatorChar);

    public static bool IsInside(string rootFull, string fullPath)
    {
        var root = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(root, PathComparison);
    }

    /// <summary>
    /// Resolves <paramref name="relative"/> under <paramref name="root"/>; throws if it would escape the root
    /// or pass through a symlink/junction below the root.
    /// </summary>
    public static string ResolveInside(string root, string relative)
    {
        var rel = NormalizeRelative(relative);
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(rootFull, ToNative(rel)));
        if (!IsInside(rootFull, full)) throw Unsafe(relative, "خارج از پوشه بازی");

        var cur = rootFull;
        foreach (var seg in rel.Split('/'))
        {
            cur = Path.Combine(cur, seg);
            if (!File.Exists(cur) && !Directory.Exists(cur)) break;
            if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0)
                throw Unsafe(relative, "عبور از میان‌بر/پیوند نمادین");
        }
        return full;
    }
}
