using System.IO.Compression;
using System.Text;
using Xunit;

namespace SonicHotspot.Core.Tests;

public class PathGuardTests
{
    [Theory]
    [InlineData("../x.txt")]
    [InlineData("a/../../b.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("C:\\Windows\\x.dll")]
    [InlineData("a/b:stream")]
    [InlineData("data/CON")]
    [InlineData("data/nul.txt")]
    [InlineData("a//b")]
    [InlineData("data/file.")]
    [InlineData("data\\..\\..\\x")]
    [InlineData("")]
    public void Rejects_unsafe_relative_paths(string p)
    {
        var e = T.FailsSync(() => PathGuard.NormalizeRelative(p));
        Assert.Equal(ErrorCode.UnsafePath, e.Code);
    }

    [Fact]
    public void Accepts_and_normalizes_safe_paths()
    {
        Assert.Equal("data/loc/fa.bin", PathGuard.NormalizeRelative("data\\loc\\fa.bin"));
        Assert.Equal("data/فارسی/فونت.ttf", PathGuard.NormalizeRelative("data/فارسی/فونت.ttf"));
    }

    [Fact]
    public void ResolveInside_stays_inside_root()
    {
        using var env = new TestEnv();
        var full = PathGuard.ResolveInside(env.GameDir, "data/loc/fa.bin");
        Assert.True(PathGuard.IsInside(env.GameDir, full));
        T.FailsSync(() => PathGuard.ResolveInside(env.GameDir, "../outside.txt"));
    }

    [Fact]
    public void ResolveInside_rejects_symlinked_directories()
    {
        if (OperatingSystem.IsWindows()) return; // creating symlinks needs elevation on Windows
        using var env = new TestEnv();
        var outside = Path.Combine(env.Root, "outside");
        Directory.CreateDirectory(outside);
        Directory.CreateSymbolicLink(Path.Combine(env.GameDir, "link"), outside);
        var e = T.FailsSync(() => PathGuard.ResolveInside(env.GameDir, "link/evil.txt"));
        Assert.Equal(ErrorCode.UnsafePath, e.Code);
    }
}

public class PackageTests
{
    [Fact]
    public void Valid_package_opens_and_exposes_manifest()
    {
        using var env = new TestEnv();
        using var pkg = PatchPackage.Open(env.Package(b => b.Replace("data/loc/fa.bin", "x").Add("data/new.txt", "y")));
        Assert.Equal("fa-test", pkg.Manifest.Id);
        Assert.Equal(2, pkg.Manifest.Files.Count);
        Assert.False(pkg.ContainsExecutableContent);
    }

    [Fact]
    public void Detects_executable_content()
    {
        using var env = new TestEnv();
        using var pkg = PatchPackage.Open(env.Package(b => b.Add("mods/hook.dll", "MZ")));
        Assert.True(pkg.ContainsExecutableContent);
    }

    [Fact]
    public void Zip_slip_entry_is_rejected_and_nothing_is_written_outside()
    {
        using var env = new TestEnv();
        var zip = env.Package(b =>
        {
            b.Replace("data/loc/fa.bin", "x");
            b.ExtraEntries.Add(("../evil.txt", Encoding.UTF8.GetBytes("pwned")));
        });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
        Assert.False(File.Exists(Path.Combine(env.Root, "evil.txt")));
    }

    [Fact]
    public void Absolute_entry_name_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => { b.Replace("data/loc/fa.bin", "x"); b.ExtraEntries.Add(("/tmp/evil.txt", new byte[] { 1 })); });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Missing_manifest_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => { b.Replace("data/loc/fa.bin", "x"); b.OmitManifest = true; });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Broken_manifest_json_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => { b.Replace("data/loc/fa.bin", "x"); b.RawManifest = "{ not json"; });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Manifest_target_traversal_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b =>
        {
            b.Payload["files/evil"] = new byte[] { 1 };
            b.Files.Add(new ManifestFile { Source = "files/evil", Target = "../../evil.dll", Action = InstallAction.Add, Sha256 = T.Sha(new byte[] { 1 }) });
        });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Manifest_source_missing_from_zip_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b =>
        {
            b.Files.Add(new ManifestFile { Source = "files/none.bin", Target = "data/none.bin", Action = InstallAction.Add, Sha256 = T.Sha("a") });
        });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Duplicate_targets_are_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "a").Replace("DATA/loc/FA.bin", "b"));
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Invalid_id_version_and_hash_are_rejected()
    {
        using var env = new TestEnv();
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(env.Package(b => { b.Id = "Bad Id!"; b.Replace("data/loc/fa.bin", "x"); }))).Code);
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(env.Package(b => { b.Version = "abc"; b.Replace("data/loc/fa.bin", "x"); }))).Code);
        var zip = env.Package(b =>
        {
            b.Replace("data/loc/fa.bin", "x");
            b.Files[0] = b.Files[0] with { Sha256 = "123" };
        });
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip)).Code);
    }

    [Fact]
    public void Truncated_or_non_zip_files_are_rejected()
    {
        using var env = new TestEnv();
        var good = env.Package(b => b.Replace("data/loc/fa.bin", new string('x', 5000)));
        var bytes = File.ReadAllBytes(good);
        var cut = Path.Combine(env.Root, "cut.zip");
        File.WriteAllBytes(cut, bytes[..(bytes.Length / 2)]);
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(cut)).Code);

        var txt = Path.Combine(env.Root, "fake.zip");
        File.WriteAllText(txt, "this is not a zip");
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(txt)).Code);
    }

    [Fact]
    public void Compression_bomb_is_rejected()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", new string('\0', 6 << 20)));
        var limits = new PackageLimits { RatioCheckMinBytes = 1 << 20, MaxCompressionRatio = 50 };
        Assert.Equal(ErrorCode.InvalidPackage, T.FailsSync(() => PatchPackage.Open(zip, limits)).Code);
    }

    [Fact]
    public async Task Payload_hash_mismatch_is_detected_before_anything_is_installed()
    {
        using var env = new TestEnv();
        var zip = env.Package(b =>
        {
            b.Replace("data/loc/fa.bin", "tampered");
            b.Files[0] = b.Files[0] with { Sha256 = T.Sha("something else") };
        });
        using var pkg = PatchPackage.Open(zip);
        Assert.Equal(ErrorCode.HashMismatch, (await T.Fails(() => pkg.VerifyPayloadAsync())).Code);

        var before = env.Snapshot();
        Assert.Equal(ErrorCode.HashMismatch, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.Equal(before, env.Snapshot());
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
        Assert.Empty(Directory.GetFiles(env.Paths.JournalDir));
    }
}
