using System.Text.Json;

namespace SonicHotspot.Core;

/// <summary>
/// Lists Persian patches published as GitHub Releases. Each release carries a patches.json index and the .zip packages it lists.
/// The SHA-256 in the index (same release, HTTPS) is verified on download, then the package manifest is verified again on install.
/// </summary>
public sealed class PatchRepositoryClient
{
    public const string IndexAssetName = "patches.json";
    public const long MaxPackageBytes = 2L << 30;

    readonly GitHubClient _gh;
    readonly Downloader _dl;
    readonly OperationLog _log;

    public PatchRepositoryClient(GitHubClient gh, Downloader dl, OperationLog log) { _gh = gh; _dl = dl; _log = log; }

    public async Task<IReadOnlyList<RemotePatch>> ListAsync(string repo, bool includePrereleases, CancellationToken ct = default)
    {
        var best = new Dictionary<string, RemotePatch>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in await _gh.GetReleasesAsync(repo, ct))
        {
            if (rel.Prerelease && !includePrereleases) continue;
            var idx = rel.Assets.FirstOrDefault(a => a.Name.Equals(IndexAssetName, StringComparison.OrdinalIgnoreCase));
            if (idx is null) continue;

            PatchIndex index;
            try { index = JsonStore.Deserialize<PatchIndex>(await _gh.GetTextAsync(idx.BrowserDownloadUrl, 1 << 20, ct)); }
            catch (JsonException) { _log.Warn($"patches.json در انتشار {rel.TagName} نامعتبر است."); continue; }
            if (index.SchemaVersion != 1) { _log.Warn($"نسخه ساختار patches.json در {rel.TagName} پشتیبانی نمی‌شود."); continue; }

            foreach (var e in index.Patches)
            {
                if (!GameCatalog.IsValidId(e.Id) || !GameCatalog.IsValidId(e.GameId) || !HashUtil.IsValidSha256(e.Sha256)
                    || !VersionUtil.TryParse(e.Version, out _) || e.Size <= 0 || e.Size > MaxPackageBytes)
                { _log.Warn($"ورودی نامعتبر در patches.json ({rel.TagName}): {e.Id}"); continue; }
                var asset = rel.Assets.FirstOrDefault(a => a.Name.Equals(e.Asset, StringComparison.Ordinal));
                if (asset is null || !asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                var cand = new RemotePatch(e, asset.BrowserDownloadUrl, rel.TagName, repo);
                if (!best.TryGetValue(e.Id, out var cur) || VersionUtil.Compare(e.Version, cur.Entry.Version) > 0) best[e.Id] = cand;
            }
        }
        return best.Values.OrderBy(p => p.Entry.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Downloads + verifies the package, checks it really is the advertised patch, and imports it into the library.</summary>
    public async Task<LibraryEntry> DownloadToLibraryAsync(RemotePatch p, PatchLibrary library, AppPaths paths,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var tmp = Path.Combine(paths.DownloadsDir, $"{Guid.NewGuid():N}.zip");
        try
        {
            await _dl.DownloadAsync(p.DownloadUrl, tmp, p.Entry.Sha256, MaxPackageBytes, p.Entry.Size, progress, ct);
            using (var pkg = PatchPackage.Open(tmp))
            {
                if (!string.Equals(pkg.Manifest.Id, p.Entry.Id, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(pkg.Manifest.GameId, p.Entry.GameId, StringComparison.OrdinalIgnoreCase)
                    || VersionUtil.Compare(pkg.Manifest.Version, p.Entry.Version) != 0)
                    throw new SonicException(ErrorCode.InvalidPackage, "محتوای بسته دانلودشده با اطلاعات منتشرشده یکی نیست؛ رد شد.");
            }
            return library.Import(tmp, $"github:{p.Repository}@{p.ReleaseTag}");
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }
}
