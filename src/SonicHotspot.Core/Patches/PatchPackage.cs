using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SonicHotspot.Core;

public sealed class PackageLimits
{
    public int MaxEntries { get; init; } = 20_000;
    public long MaxTotalBytes { get; init; } = 4L << 30;
    public long MaxFileBytes { get; init; } = 2L << 30;
    public int MaxManifestBytes { get; init; } = 1 << 20;
    public double MaxCompressionRatio { get; init; } = 1000;
    public long RatioCheckMinBytes { get; init; } = 8L << 20;
}

/// <summary>
/// A validated .zip patch package: manifest.json + payload files. Nothing is ever extracted by entry name;
/// payload is only read through the manifest, so zip-slip is structurally impossible.
/// </summary>
public sealed partial class PatchPackage : IDisposable
{
    public const string ManifestName = "manifest.json";

    readonly ZipArchive _zip;
    readonly Dictionary<string, ZipArchiveEntry> _entries;
    public string Path { get; }
    public PatchManifest Manifest { get; }
    public long FileSize { get; }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,62}$")]
    private static partial Regex IdPattern();

    static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".msi", ".scr",
        ".com", ".lnk", ".jar", ".sys", ".cpl", ".reg", ".hta", ".asi",
    };

    PatchPackage(string path, ZipArchive zip, Dictionary<string, ZipArchiveEntry> entries, PatchManifest manifest, long size)
    {
        Path = path; _zip = zip; _entries = entries; Manifest = manifest; FileSize = size;
    }

    static SonicException Invalid(string msg, Exception? inner = null) => new(ErrorCode.InvalidPackage, "بسته فارسی‌ساز نامعتبر است: " + msg, inner);

    public static bool IsExecutablePath(string path) => ExecutableExtensions.Contains(System.IO.Path.GetExtension(path));

    public bool ContainsExecutableContent => Manifest.Files.Any(f => IsExecutablePath(f.Target) || IsExecutablePath(f.Source));

    public static PatchPackage Open(string path, PackageLimits? limits = null)
    {
        limits ??= new PackageLimits();
        FileStream fs;
        ZipArchive zip;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw Invalid("فایل بسته قابل خواندن نیست.", ex);
        }
        try
        {
            zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            fs.Dispose();
            throw Invalid("فایل ZIP خراب یا ناقص است.", ex);
        }

        try
        {
            var entries = IndexAndInspect(zip, limits);
            var manifest = ReadManifest(entries, limits);
            ValidateManifest(manifest, entries);
            return new PatchPackage(path, zip, entries, manifest, fs.Length);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    static Dictionary<string, ZipArchiveEntry> IndexAndInspect(ZipArchive zip, PackageLimits lim)
    {
        if (zip.Entries.Count > lim.MaxEntries) throw Invalid("تعداد فایل‌های بسته بیش‌ازحد زیاد است.");
        var map = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var e in zip.Entries)
        {
            var isDir = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
            string name;
            try { name = PathGuard.NormalizeRelative(isDir ? e.FullName.TrimEnd('/', '\\') : e.FullName); }
            catch (SonicException ex) { throw Invalid($"مسیر مشکوک در داخل بسته: «{e.FullName}»", ex); }
            if (isDir) continue;
            if (!map.TryAdd(name, e)) throw Invalid($"فایل تکراری در بسته: «{name}»");
            if (e.Length > lim.MaxFileBytes) throw Invalid($"حجم فایل «{name}» بیش‌ازحد مجاز است.");
            total += e.Length;
            if (total > lim.MaxTotalBytes) throw Invalid("حجم کل محتویات بسته بیش‌ازحد مجاز است.");
            if (e.Length > 0 && e.CompressedLength == 0) throw Invalid($"داده فایل «{name}» معتبر نیست.");
            if (e.Length >= lim.RatioCheckMinBytes && e.CompressedLength > 0
                && (double)e.Length / e.CompressedLength > lim.MaxCompressionRatio)
                throw Invalid($"نسبت فشرده‌سازی فایل «{name}» غیرعادی است (مشکوک به بمب فشرده).");
        }
        return map;
    }

    static PatchManifest ReadManifest(Dictionary<string, ZipArchiveEntry> entries, PackageLimits lim)
    {
        if (!entries.TryGetValue(ManifestName, out var me)) throw Invalid("فایل manifest.json در بسته نیست.");
        if (me.Length > lim.MaxManifestBytes) throw Invalid("فایل manifest.json بیش‌ازحد بزرگ است.");
        try
        {
            using var s = me.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (ms.Length > lim.MaxManifestBytes) throw Invalid("فایل manifest.json بیش‌ازحد بزرگ است.");
            return JsonStore.Deserialize<PatchManifest>(System.Text.Encoding.UTF8.GetString(ms.ToArray()));
        }
        catch (JsonException ex) { throw Invalid("ساختار manifest.json درست نیست.", ex); }
        catch (InvalidDataException ex) { throw Invalid("manifest.json خراب است.", ex); }
    }

    static void ValidateManifest(PatchManifest m, Dictionary<string, ZipArchiveEntry> entries)
    {
        if (m.SchemaVersion != 1) throw Invalid($"نسخه ساختار manifest پشتیبانی نمی‌شود ({m.SchemaVersion}).");
        if (!IdPattern().IsMatch(m.Id)) throw Invalid("شناسه فارسی‌ساز (id) معتبر نیست؛ فقط حروف کوچک انگلیسی، عدد و خط تیره.");
        if (!IdPattern().IsMatch(m.GameId)) throw Invalid("شناسه بازی (gameId) معتبر نیست.");
        if (string.IsNullOrWhiteSpace(m.Name)) throw Invalid("نام فارسی‌ساز خالی است.");
        if (!VersionUtil.TryParse(m.Version, out _)) throw Invalid("شماره نسخه فارسی‌ساز معتبر نیست.");
        if (m.Files.Count == 0) throw Invalid("هیچ فایلی در manifest تعریف نشده است.");
        if (m.Files.Count > 10_000) throw Invalid("تعداد فایل‌های manifest بیش‌ازحد است.");

        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in m.Files)
        {
            string src, tgt;
            try { src = PathGuard.NormalizeRelative(f.Source); tgt = PathGuard.NormalizeRelative(f.Target); }
            catch (SonicException ex) { throw Invalid(ex.Message, ex); }
            if (src.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)) throw Invalid("manifest.json نمی‌تواند به‌عنوان فایل نصبی تعریف شود.");
            if (!entries.ContainsKey(src)) throw Invalid($"فایل «{src}» در بسته وجود ندارد.");
            if (!HashUtil.IsValidSha256(f.Sha256)) throw Invalid($"هش SHA-256 فایل «{tgt}» معتبر نیست.");
            if (f.OriginalSha256.Any(h => !HashUtil.IsValidSha256(h))) throw Invalid($"هش فایل اصلی «{tgt}» معتبر نیست.");
            if (!targets.Add(tgt)) throw Invalid($"مقصد تکراری در manifest: «{tgt}»");
            if (!Enum.IsDefined(f.Action)) throw Invalid($"نوع عملیات فایل «{tgt}» معتبر نیست.");
        }
        foreach (var rf in m.RequiredGameFiles)
        {
            try { PathGuard.NormalizeRelative(rf); } catch (SonicException ex) { throw Invalid(ex.Message, ex); }
        }
    }

    public IReadOnlyList<(ManifestFile File, string NormalizedTarget, string NormalizedSource)> NormalizedFiles() =>
        Manifest.Files.Select(f => (f, PathGuard.NormalizeRelative(f.Target), PathGuard.NormalizeRelative(f.Source))).ToList();

    public Stream OpenEntry(string source) =>
        _entries.TryGetValue(PathGuard.NormalizeRelative(source), out var e)
            ? e.Open()
            : throw Invalid($"فایل «{source}» در بسته نیست.");

    public long EntryLength(string source) => _entries[PathGuard.NormalizeRelative(source)].Length;

    /// <summary>Reads every payload file and compares size and SHA-256 with the manifest. Touches nothing outside the package.</summary>
    public async Task VerifyPayloadAsync(IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var files = NormalizedFiles();
        long done = 0, total = Math.Max(1, files.Sum(f => EntryLength(f.NormalizedSource)));
        foreach (var (file, target, source) in files)
        {
            ct.ThrowIfCancellationRequested();
            var declared = EntryLength(source);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long read = 0;
            try
            {
                await using var s = OpenEntry(source);
                var buf = new byte[81920];
                int n;
                while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    read += n;
                    if (read > declared) throw new SonicException(ErrorCode.HashMismatch, $"حجم واقعی فایل «{target}» با اطلاعات بسته نمی‌خواند.");
                    hash.AppendData(buf, 0, n);
                    done += n;
                    progress?.Report(new(done * 100.0 / total, $"بررسی صحت فایل‌های بسته… ({target})"));
                }
            }
            catch (InvalidDataException ex)
            {
                throw new SonicException(ErrorCode.HashMismatch, $"فایل «{target}» داخل بسته خراب است.", ex);
            }
            if (read != declared || !HashUtil.Eq(Convert.ToHexStringLower(hash.GetHashAndReset()), file.Sha256))
                throw new SonicException(ErrorCode.HashMismatch, $"هش فایل «{target}» با manifest مطابقت ندارد؛ بسته خراب یا دست‌کاری شده است.");
        }
    }

    public async Task<string> ComputeSha256Async(CancellationToken ct = default) => await HashUtil.Sha256FileAsync(Path, ct);

    public void Dispose() => _zip.Dispose();
}
