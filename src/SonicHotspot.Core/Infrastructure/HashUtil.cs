using System.Security.Cryptography;

namespace SonicHotspot.Core;

public static class HashUtil
{
    public static async Task<string> Sha256FileAsync(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
    }

    public static async Task<string> Sha256StreamAsync(Stream s, CancellationToken ct = default) =>
        Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct).ConfigureAwait(false));

    public static bool IsValidSha256(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);

    public static bool Eq(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
