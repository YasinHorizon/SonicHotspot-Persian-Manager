using System.Net.Http.Json;
using System.Text.Json;

namespace SonicHotspot.Core;

/// <summary>Reads public GitHub Releases (no token needed, none stored).</summary>
public sealed class GitHubClient
{
    readonly HttpClient _http;
    public GitHubClient(HttpClient http) => _http = http;

    public static HttpClient CreateHttpClient(string appVersion, HttpMessageHandler? handler = null)
    {
        var c = handler is null ? new HttpClient() : new HttpClient(handler);
        c.Timeout = TimeSpan.FromSeconds(60);
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"SonicHotspot-PersianManager/{appVersion}");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    static void CheckRepo(string repo)
    {
        if (!SettingsStore.IsValidRepo(repo))
            throw new SonicException(ErrorCode.NotConfigured, "آدرس مخزن GitHub باید به شکل «نام‌کاربری/نام‌مخزن» باشد.");
    }

    public async Task<IReadOnlyList<GitHubRelease>> GetReleasesAsync(string repo, CancellationToken ct = default)
    {
        CheckRepo(repo);
        try
        {
            using var resp = await _http.GetAsync($"https://api.github.com/repos/{repo}/releases?per_page=30", ct).ConfigureAwait(false);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new SonicException(ErrorCode.Network, "مخزن یا انتشاری در GitHub پیدا نشد.");
            if (!resp.IsSuccessStatusCode)
                throw new SonicException(ErrorCode.Network, $"GitHub پاسخ ناموفق داد (کد {(int)resp.StatusCode}).");
            var list = await resp.Content.ReadFromJsonAsync<List<GitHubRelease>>(JsonStore.Options, ct).ConfigureAwait(false);
            return (list ?? new()).Where(r => !r.Draft).ToList();
        }
        catch (HttpRequestException ex) { throw new SonicException(ErrorCode.Network, "اتصال به اینترنت یا GitHub برقرار نشد.", ex); }
        catch (JsonException ex) { throw new SonicException(ErrorCode.Network, "پاسخ GitHub قابل خواندن نبود.", ex); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new SonicException(ErrorCode.Network, "زمان انتظار برای پاسخ GitHub تمام شد.", ex); }
    }

    public async Task<string> GetTextAsync(string url, int maxBytes, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Downloader.IsAllowedHost(uri))
            throw new SonicException(ErrorCode.DownloadRejected, "فقط دریافت از GitHub (با HTTPS) مجاز است.");
        try
        {
            using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.RequestMessage?.RequestUri is { } f && !Downloader.IsAllowedHost(f))
                throw new SonicException(ErrorCode.DownloadRejected, "درخواست به آدرس غیرمجاز هدایت شد.");
            if (!resp.IsSuccessStatusCode) throw new SonicException(ErrorCode.Network, $"دریافت ناموفق بود (کد {(int)resp.StatusCode}).");
            await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[8192];
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > maxBytes) throw new SonicException(ErrorCode.DownloadRejected, "پاسخ بیش‌ازحد بزرگ است.");
            }
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (HttpRequestException ex) { throw new SonicException(ErrorCode.Network, "اتصال به اینترنت یا GitHub برقرار نشد.", ex); }
    }
}
