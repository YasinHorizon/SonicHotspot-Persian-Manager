using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SonicHotspot.Core.Tests;

sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
{
    public List<string> Requests { get; } = new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!.ToString());
        var r = f(request);
        r.RequestMessage ??= request;
        return Task.FromResult(r);
    }
}

public class OnlineTests
{
    const string Repo = "someone/patches";

    static HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };
    static HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(o), Encoding.UTF8, "application/json") };

    [Fact]
    public async Task Downloader_accepts_matching_hash_and_leaves_no_part_file()
    {
        using var env = new TestEnv();
        var data = Encoding.UTF8.GetBytes("hello patch");
        var dl = new Downloader(new HttpClient(new FakeHandler(_ => Bytes(data))));
        var dest = Path.Combine(env.Root, "ok.zip");
        await dl.DownloadAsync("https://github.com/a/b/releases/download/v1/x.zip", dest, T.Sha(data), 1000, data.Length);
        Assert.Equal(data, File.ReadAllBytes(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Downloader_rejects_wrong_hash_and_deletes_everything()
    {
        using var env = new TestEnv();
        var dl = new Downloader(new HttpClient(new FakeHandler(_ => Bytes(new byte[] { 1, 2, 3 }))));
        var dest = Path.Combine(env.Root, "bad.zip");
        var e = await T.Fails(() => dl.DownloadAsync("https://github.com/a/b/x.zip", dest, T.Sha("other"), 1000));
        Assert.Equal(ErrorCode.HashMismatch, e.Code);
        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Downloader_enforces_host_scheme_size_and_missing_hash()
    {
        using var env = new TestEnv();
        var data = new byte[100];
        var dl = new Downloader(new HttpClient(new FakeHandler(_ => Bytes(data))));
        var dest = Path.Combine(env.Root, "x.zip");
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => dl.DownloadAsync("https://evil.example.com/x.zip", dest, T.Sha(data), 1000))).Code);
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => dl.DownloadAsync("http://github.com/x.zip", dest, T.Sha(data), 1000))).Code);
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => dl.DownloadAsync("https://github.com/x.zip", dest, T.Sha(data), 50))).Code);
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => dl.DownloadAsync("https://github.com/x.zip", dest, "", 1000))).Code);
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public async Task Downloader_rejects_redirect_to_foreign_host()
    {
        using var env = new TestEnv();
        var handler = new FakeHandler(req =>
        {
            var r = Bytes(new byte[] { 1 });
            r.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.com/payload.zip");
            return r;
        });
        var dl = new Downloader(new HttpClient(handler));
        var dest = Path.Combine(env.Root, "x.zip");
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => dl.DownloadAsync("https://github.com/a/b/x.zip", dest, T.Sha(new byte[] { 1 }), 1000))).Code);
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public async Task Downloader_reports_http_errors_in_persian_domain_errors()
    {
        using var env = new TestEnv();
        var dl = new Downloader(new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
        Assert.Equal(ErrorCode.Network, (await T.Fails(() => dl.DownloadAsync("https://github.com/x.zip", Path.Combine(env.Root, "x.zip"), T.Sha("a"), 1000))).Code);
        var offline = new Downloader(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("no internet"))));
        Assert.Equal(ErrorCode.Network, (await T.Fails(() => offline.DownloadAsync("https://github.com/x.zip", Path.Combine(env.Root, "y.zip"), T.Sha("a"), 1000))).Code);
    }

    static (PatchRepositoryClient client, FakeHandler handler, byte[] zip, string sha) RepoWith(TestEnv env, Func<byte[], string, object> indexFor)
    {
        var zipBytes = File.ReadAllBytes(env.Package(b => b.Replace("data/loc/fa.bin", "remote")));
        var sha = T.Sha(zipBytes);
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://api.github.com/repos/" + Repo + "/releases"))
                return Json(new object[]
                {
                    new { tag_name = "v1.0.0", draft = false, prerelease = false, assets = new object[] {
                        new { name = "patches.json", size = 10, browser_download_url = "https://github.com/someone/patches/releases/download/v1.0.0/patches.json" },
                        new { name = "fa-test-1.0.0.zip", size = zipBytes.Length, browser_download_url = "https://github.com/someone/patches/releases/download/v1.0.0/fa-test-1.0.0.zip" } } },
                    new { tag_name = "v2.0.0-beta", draft = false, prerelease = true, assets = new object[] {
                        new { name = "patches.json", size = 10, browser_download_url = "https://github.com/someone/patches/releases/download/v2.0.0-beta/patches.json" } } },
                });
            if (url.EndsWith("v1.0.0/patches.json")) return Json(indexFor(zipBytes, sha));
            if (url.EndsWith("fa-test-1.0.0.zip")) return Bytes(zipBytes);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var http = new HttpClient(handler);
        var client = new PatchRepositoryClient(new GitHubClient(http), new Downloader(http), env.Log);
        return (client, handler, zipBytes, sha);
    }

    static object GoodIndex(byte[] zip, string sha) => new
    {
        schemaVersion = 1,
        patches = new object[]
        {
            new { id = "fa-test", name = "فارسی‌ساز آزمایشی", gameId = "sonic-test", version = "1.0.0", asset = "fa-test-1.0.0.zip", sha256 = sha, size = zip.Length },
            new { id = "BAD ID", name = "x", gameId = "sonic-test", version = "1.0.0", asset = "fa-test-1.0.0.zip", sha256 = sha, size = zip.Length },
            new { id = "no-asset", name = "x", gameId = "sonic-test", version = "1.0.0", asset = "missing.zip", sha256 = sha, size = zip.Length },
        },
    };

    [Fact]
    public async Task Repository_lists_valid_patches_skips_invalid_and_prereleases()
    {
        using var env = new TestEnv();
        var (client, handler, _, _) = RepoWith(env, GoodIndex);
        var list = await client.ListAsync(Repo, includePrereleases: false);
        var p = Assert.Single(list);
        Assert.Equal("fa-test", p.Entry.Id);
        Assert.DoesNotContain(handler.Requests, r => r.Contains("v2.0.0-beta/patches.json"));
    }

    [Fact]
    public async Task Repository_download_verifies_hash_and_imports_into_library()
    {
        using var env = new TestEnv();
        var (client, _, _, _) = RepoWith(env, GoodIndex);
        var lib = new PatchLibrary(env.Paths.LibraryDir, env.Log);
        var remote = (await client.ListAsync(Repo, false)).Single();

        var entry = await client.DownloadToLibraryAsync(remote, lib, env.Paths);

        Assert.Equal("fa-test", entry.Manifest.Id);
        Assert.StartsWith("github:", entry.Source);
        Assert.Single(lib.List());
        Assert.Empty(Directory.GetFiles(env.Paths.DownloadsDir));
    }

    [Fact]
    public async Task Repository_download_rejects_wrong_hash_and_mismatching_manifest()
    {
        using var env = new TestEnv();
        var lib = new PatchLibrary(env.Paths.LibraryDir, env.Log);

        var (badHash, _, _, _) = RepoWith(env, (zip, sha) => new { schemaVersion = 1, patches = new object[] {
            new { id = "fa-test", name = "x", gameId = "sonic-test", version = "1.0.0", asset = "fa-test-1.0.0.zip", sha256 = T.Sha("wrong"), size = zip.Length } } });
        var r1 = (await badHash.ListAsync(Repo, false)).Single();
        Assert.Equal(ErrorCode.HashMismatch, (await T.Fails(() => badHash.DownloadToLibraryAsync(r1, lib, env.Paths))).Code);

        var (liar, _, _, _) = RepoWith(env, (zip, sha) => new { schemaVersion = 1, patches = new object[] {
            new { id = "another-patch", name = "x", gameId = "sonic-test", version = "1.0.0", asset = "fa-test-1.0.0.zip", sha256 = sha, size = zip.Length } } });
        var r2 = (await liar.ListAsync(Repo, false)).Single();
        Assert.Equal(ErrorCode.InvalidPackage, (await T.Fails(() => liar.DownloadToLibraryAsync(r2, lib, env.Paths))).Code);

        Assert.Empty(lib.List());
        Assert.Empty(Directory.GetFiles(env.Paths.DownloadsDir));
    }

    [Fact]
    public async Task Invalid_repo_name_is_rejected_and_offline_is_reported()
    {
        using var env = new TestEnv();
        var gh = new GitHubClient(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("offline"))));
        Assert.Equal(ErrorCode.NotConfigured, (await T.Fails(() => gh.GetReleasesAsync("not a repo", CancellationToken.None))).Code);
        Assert.Equal(ErrorCode.Network, (await T.Fails(() => gh.GetReleasesAsync(Repo, CancellationToken.None))).Code);
    }

    static AppUpdateChecker CheckerFor(object releases, byte[]? installer = null)
    {
        var handler = new FakeHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://api.github.com/")) return Json(releases);
            if (url.EndsWith("-setup.exe.sha256")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(T.Sha(installer ?? Array.Empty<byte>()) + "  setup.exe\n") };
            if (url.EndsWith("-setup.exe")) return Bytes(installer ?? Array.Empty<byte>());
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var http = new HttpClient(handler);
        return new AppUpdateChecker(new GitHubClient(http), new Downloader(http));
    }

    [Fact]
    public async Task Update_checker_detects_newer_version_and_reads_sha_from_sidecar_or_digest()
    {
        var setup = Encoding.UTF8.GetBytes("installer-bytes");
        var releases = new object[]
        {
            new { tag_name = "v0.9.0", draft = false, prerelease = false, body = "old", assets = Array.Empty<object>() },
            new { tag_name = "v1.2.0", draft = false, prerelease = false, body = "- تغییرات", assets = new object[] {
                new { name = "SonicHotspotPersianManager-1.2.0-setup.exe", size = setup.Length, browser_download_url = "https://github.com/o/r/releases/download/v1.2.0/SonicHotspotPersianManager-1.2.0-setup.exe" },
                new { name = "SonicHotspotPersianManager-1.2.0-setup.exe.sha256", size = 80, browser_download_url = "https://github.com/o/r/releases/download/v1.2.0/SonicHotspotPersianManager-1.2.0-setup.exe.sha256" },
                new { name = "SonicHotspotPersianManager-1.2.0-portable.zip", size = 5, digest = "sha256:" + T.Sha("portable"), browser_download_url = "https://github.com/o/r/releases/download/v1.2.0/SonicHotspotPersianManager-1.2.0-portable.zip" } } },
        };
        var checker = CheckerFor(releases, setup);

        var info = await checker.CheckAsync("o/r", "1.0.0", false);
        Assert.True(info.IsNewer);
        Assert.Equal("1.2.0", info.LatestVersion);
        Assert.Contains("تغییرات", info.Notes);
        Assert.Equal(T.Sha(setup), info.InstallerSha256);
        Assert.Equal(T.Sha("portable"), info.PortableSha256);

        using var env = new TestEnv();
        var path = await checker.DownloadAsync(info, portable: false, env.Root);
        Assert.Equal(setup, File.ReadAllBytes(path));

        var same = await checker.CheckAsync("o/r", "1.2.0", false);
        Assert.False(same.IsNewer);
    }

    [Fact]
    public async Task Update_download_is_refused_when_no_hash_is_published()
    {
        var releases = new object[]
        {
            new { tag_name = "v2.0.0", draft = false, prerelease = false, body = "", assets = new object[] {
                new { name = "App-2.0.0-setup.exe", size = 5, browser_download_url = "https://github.com/o/r/releases/download/v2.0.0/App-2.0.0-setup.exe" } } },
        };
        var checker = CheckerFor(releases);
        var info = await checker.CheckAsync("o/r", "1.0.0", false);
        Assert.Null(info.InstallerSha256);
        using var env = new TestEnv();
        Assert.Equal(ErrorCode.DownloadRejected, (await T.Fails(() => checker.DownloadAsync(info, false, env.Root))).Code);
    }

    [Fact]
    public void Library_imports_valid_packages_only()
    {
        using var env = new TestEnv();
        var lib = new PatchLibrary(env.Paths.LibraryDir, env.Log);
        lib.Import(env.Package(b => b.Replace("data/loc/fa.bin", "x")));
        var bad = Path.Combine(env.Root, "bad.zip");
        File.WriteAllText(bad, "nope");
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => lib.Import(bad)).Code);
        var e = Assert.Single(lib.List());
        lib.Remove(e);
        Assert.Empty(lib.List());
    }
}
