using System.Security.Cryptography;

namespace SonicHotspot.Core;

/// <summary>Downloads to a .part file, enforces host/size limits, verifies SHA-256, then atomically moves into place.</summary>
public sealed class Downloader
{
    readonly HttpClient _http;
    public Downloader(HttpClient http) => _http = http;

    public static bool IsAllowedHost(Uri u) =>
        u.Scheme == Uri.UriSchemeHttps &&
        (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
         || u.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
         || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    public async Task DownloadAsync(string url, string destination, string expectedSha256, long maxBytes,
        long? expectedSize = null, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (!HashUtil.IsValidSha256(expectedSha256))
            throw new SonicException(ErrorCode.DownloadRejected, "هش SHA-256 مرجع برای این دانلود معتبر نیست؛ دانلود انجام نشد.");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsAllowedHost(uri))
            throw new SonicException(ErrorCode.DownloadRejected, "فقط دانلود از GitHub (با HTTPS) مجاز است.");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var part = destination + ".part";
        try
        {
            using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.RequestMessage?.RequestUri is { } finalUri && !IsAllowedHost(finalUri))
                throw new SonicException(ErrorCode.DownloadRejected, "دانلود به آدرس غیرمجاز هدایت شد و رد شد.");
            if (!resp.IsSuccessStatusCode)
                throw new SonicException(ErrorCode.Network, $"دانلود ناموفق بود (کد {(int)resp.StatusCode}).");
            var len = resp.Content.Headers.ContentLength;
            if (len is > 0 && len > maxBytes) throw new SonicException(ErrorCode.DownloadRejected, "حجم فایل بیش‌ازحد مجاز است.");
            if (expectedSize is not null && len is not null && len != expectedSize)
                throw new SonicException(ErrorCode.DownloadRejected, "حجم فایل با اطلاعات منتشرشده نمی‌خواند.");

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    total += n;
                    if (total > maxBytes) throw new SonicException(ErrorCode.DownloadRejected, "حجم دانلود بیش‌ازحد مجاز شد و متوقف شد.");
                    hash.AppendData(buf, 0, n);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    if (len is > 0) progress?.Report(new(total * 100.0 / len.Value, "در حال دریافت…"));
                }
                await dst.FlushAsync(ct).ConfigureAwait(false);
            }
            if (expectedSize is not null && total != expectedSize)
                throw new SonicException(ErrorCode.DownloadRejected, "دانلود ناقص است.");
            if (!HashUtil.Eq(Convert.ToHexStringLower(hash.GetHashAndReset()), expectedSha256))
                throw new SonicException(ErrorCode.HashMismatch, "هش فایل دانلودشده با مقدار منتشرشده نمی‌خواند؛ فایل رد شد.");
            File.Move(part, destination, overwrite: true);
            progress?.Report(new(100, "دریافت کامل شد."));
        }
        catch (HttpRequestException ex)
        {
            throw new SonicException(ErrorCode.Network, "اتصال به اینترنت یا GitHub برقرار نشد.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new SonicException(ErrorCode.Network, "زمان انتظار برای پاسخ سرور تمام شد.", ex);
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (IOException) { }
        }
    }
}
