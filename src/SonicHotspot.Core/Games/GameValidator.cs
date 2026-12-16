using System.Diagnostics;
using System.Text.RegularExpressions;

namespace SonicHotspot.Core;

public sealed record GameValidation(bool IsValid, string? ExecutablePath, string? Error, string? Version);

public interface IGameVersionReader { string? ReadVersion(string exePath); }

public sealed partial class FileVersionReader : IGameVersionReader
{
    [GeneratedRegex(@"\d+(\.\d+){0,3}")]
    private static partial Regex Digits();

    public string? ReadVersion(string exePath)
    {
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            var raw = vi.FileVersion ?? vi.ProductVersion;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var m = Digits().Match(raw.Replace(", ", "."));
            return m.Success ? m.Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}

public sealed class GameValidator
{
    readonly IGameVersionReader _versions;
    public GameValidator(IGameVersionReader? versions = null) => _versions = versions ?? new FileVersionReader();

    public GameValidation Validate(GameDefinition game, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return new(false, null, "مسیر بازی انتخاب نشده است.", null);
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(false, null, "مسیر واردشده معتبر نیست.", null);
        }
        if (!Directory.Exists(full)) return new(false, null, "پوشه انتخاب‌شده وجود ندارد.", null);
        if (IsDangerousRoot(full))
            return new(false, null, "این پوشه یک مسیر حساس سیستمی است و نمی‌تواند پوشه بازی باشد.", null);

        foreach (var exeRel in game.ExecutableNames)
        {
            try
            {
                var exe = PathGuard.ResolveInside(full, exeRel);
                if (File.Exists(exe)) return new(true, exe, null, _versions.ReadVersion(exe));
            }
            catch (SonicException) { /* try next candidate */ }
        }
        return new(false, null, $"فایل اجرایی «{game.ExecutableNames[0]}» در این پوشه پیدا نشد. پوشه اصلی نصب بازی را انتخاب کنید.", null);
    }

    static bool IsDangerousRoot(string full)
    {
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) == trimmed) return true; // drive root
        if (trimmed.Length == 0) return true;
        var specials = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return specials.Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Any(s => string.Equals(s, trimmed, PathGuard.PathComparison));
    }
}
