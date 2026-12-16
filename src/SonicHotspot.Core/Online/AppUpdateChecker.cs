namespace SonicHotspot.Core;

/// <summary>Checks the app's own GitHub Releases. Never installs anything by itself.</summary>
public sealed class AppUpdateChecker
{
    readonly GitHubClient _gh;
    readonly Downloader _dl;
    public AppUpdateChecker(GitHubClient gh, Downloader dl) { _gh = gh; _dl = dl; }

    public async Task<AppUpdateInfo> CheckAsync(string repo, string currentVersion, bool includePrereleases, CancellationToken ct = default)
    {
        var rel = (await _gh.GetReleasesAsync(repo, ct))
            .Where(r => includePrereleases || !r.Prerelease)
            .Where(r => VersionUtil.TryParse(r.TagName, out _))
            .OrderByDescending(r => { VersionUtil.TryParse(r.TagName, out var v); return v; })
            .FirstOrDefault()
            ?? throw new SonicException(ErrorCode.Network, "هیچ انتشاری برای برنامه پیدا نشد.");

        var installer = rel.Assets.FirstOrDefault(a => a.Name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase));
        var portable = rel.Assets.FirstOrDefault(a => a.Name.EndsWith("-portable.zip", StringComparison.OrdinalIgnoreCase));
        return new AppUpdateInfo(
            currentVersion, rel.TagName.TrimStart('v', 'V'), VersionUtil.Compare(rel.TagName, currentVersion) > 0,
            rel.Body ?? "", rel.TagName, installer, portable,
            await ResolveShaAsync(rel, installer, ct), await ResolveShaAsync(rel, portable, ct));
    }

    /// <summary>SHA-256 from GitHub's asset digest, else from a sibling "&lt;asset&gt;.sha256" file.</summary>
    async Task<string?> ResolveShaAsync(GitHubRelease rel, GitHubAsset? asset, CancellationToken ct)
    {
        if (asset is null) return null;
        if (asset.Digest is { } d && d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && HashUtil.IsValidSha256(d[7..]))
            return d[7..].ToLowerInvariant();
        var side = rel.Assets.FirstOrDefault(a => a.Name.Equals(asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
        if (side is null) return null;
        var text = await _gh.GetTextAsync(side.BrowserDownloadUrl, 4096, ct);
        var token = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return HashUtil.IsValidSha256(token) ? token!.ToLowerInvariant() : null;
    }

    public async Task<string> DownloadAsync(AppUpdateInfo info, bool portable, string folder,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var asset = portable ? info.PortableAsset : info.InstallerAsset;
        var sha = portable ? info.PortableSha256 : info.InstallerSha256;
        if (asset is null) throw new SonicException(ErrorCode.NotConfigured, "فایل این نسخه در انتشار پیدا نشد.");
        if (sha is null) throw new SonicException(ErrorCode.DownloadRejected, "هش SHA-256 این فایل منتشر نشده؛ برای امنیت دانلود انجام نمی‌شود.");
        var dest = Path.Combine(folder, Path.GetFileName(asset.Name));
        await _dl.DownloadAsync(asset.BrowserDownloadUrl, dest, sha, 1L << 30, asset.Size > 0 ? asset.Size : null, progress, ct);
        return dest;
    }
}
