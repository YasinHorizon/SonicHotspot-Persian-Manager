using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace SonicHotspot.Core.Tests;

public sealed class FakeProcess : IProcessChecker
{
    public bool Running { get; set; }
    public bool IsRunning(GameDefinition game, string gamePath) => Running;
}

public sealed class FakeVersions : IGameVersionReader
{
    public string? Version { get; set; }
    public string? ReadVersion(string exePath) => Version;
}

public static class T
{
    public static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    public static string Sha(string s) => Sha(Encoding.UTF8.GetBytes(s));

    public static async Task<SonicException> Fails(Func<Task> f)
    {
        try { await f(); }
        catch (SonicException e) { return e; }
        Assert.Fail("expected SonicException");
        throw new InvalidOperationException();
    }

    public static SonicException FailsSync(Action f)
    {
        try { f(); }
        catch (SonicException e) { return e; }
        Assert.Fail("expected SonicException");
        throw new InvalidOperationException();
    }
}

public sealed class PackageBuilder
{
    public string Id = "fa-test", Name = "فارسی‌ساز آزمایشی", Version = "1.0.0", GameId = "sonic-test";
    public List<string> CompatibleVersions = new();
    public List<string> Required = new();
    public List<ManifestFile> Files = new();
    public Dictionary<string, byte[]> Payload = new();
    public List<(string Name, byte[] Data)> ExtraEntries = new();
    public string? RawManifest;
    public bool OmitManifest;

    public PackageBuilder Replace(string target, string content, params string[] originals) => AddFile(target, content, InstallAction.Replace, originals);
    public PackageBuilder Add(string target, string content) => AddFile(target, content, InstallAction.Add);

    PackageBuilder AddFile(string target, string content, InstallAction action, params string[] originals)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var src = "files/" + target;
        Payload[src] = bytes;
        Files.Add(new ManifestFile { Source = src, Target = target, Action = action, Sha256 = T.Sha(bytes), OriginalSha256 = originals.ToList() });
        return this;
    }

    public string Build(string path)
    {
        var manifest = new PatchManifest
        {
            Id = Id, Name = Name, Version = Version, GameId = GameId,
            CompatibleGameVersions = CompatibleVersions, RequiredGameFiles = Required, Files = Files,
        };
        using var fs = new FileStream(path, FileMode.Create);
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            if (!OmitManifest) WriteEntry(zip, "manifest.json", Encoding.UTF8.GetBytes(RawManifest ?? JsonStore.Serialize(manifest)));
            foreach (var (name, data) in Payload) WriteEntry(zip, name, data);
            foreach (var (name, data) in ExtraEntries) WriteEntry(zip, name, data);
        }
        return path;
    }

    static void WriteEntry(ZipArchive zip, string name, byte[] data)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var s = e.Open();
        s.Write(data, 0, data.Length);
    }
}

public sealed class TestEnv : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sfa-tests-" + Guid.NewGuid().ToString("N"));
    public AppPaths Paths { get; }
    public InstallStore Store { get; }
    public OperationLog Log { get; } = new();
    public FakeProcess Proc { get; } = new();
    public FakeVersions Versions { get; } = new() { Version = "1.0.0" };
    public InstallEngine Install { get; }
    public UninstallEngine Uninstall { get; }
    public string GameDir { get; }
    public GameDefinition Game { get; } = new()
    {
        Id = "sonic-test", Name = "Sonic Test", ExecutableNames = { "SonicTest.exe" },
    };
    int _n;

    public TestEnv()
    {
        Directory.CreateDirectory(Root);
        Paths = new AppPaths(Path.Combine(Root, "appdata"));
        Paths.EnsureCreated();
        Store = new InstallStore(Paths.InstallsDir);
        Install = new InstallEngine(Paths, Store, Log, Proc, Versions);
        Uninstall = new UninstallEngine(Paths, Store, Log, Proc);
        GameDir = Path.Combine(Root, "game");
        Directory.CreateDirectory(Path.Combine(GameDir, "data", "loc"));
        File.WriteAllText(Path.Combine(GameDir, "SonicTest.exe"), "exe-original");
        File.WriteAllText(Path.Combine(GameDir, "data", "loc", "fa.bin"), "original-fa");
        File.WriteAllText(Path.Combine(GameDir, "data", "font.dat"), "original-font");
    }

    public string GamePath(string rel) => Path.Combine(GameDir, rel.Replace('/', Path.DirectorySeparatorChar));

    public string Package(Action<PackageBuilder>? customize = null, string? name = null)
    {
        var b = new PackageBuilder();
        customize?.Invoke(b);
        return b.Build(Path.Combine(Root, name ?? $"pkg{++_n}.zip"));
    }

    public Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(GameDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(GameDir, f).Replace('\\', '/'), f => T.Sha(File.ReadAllBytes(f)));

    public async Task<InstallRecord> InstallZip(string zip, InstallOptions? o = null, CancellationToken ct = default)
    {
        using var pkg = PatchPackage.Open(zip);
        return await Install.InstallAsync(pkg, Game, GameDir, o, null, ct);
    }

    public int FilesIn(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count() : 0;

    public void Dispose()
    {
        // best-effort cleanup of the temp folder: read-only files/folders (e.g. restored read-only game files)
        // must not break it, and a transient lock (antivirus) gets a couple of retries
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { TestFs.ForceDelete(Root); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }
}

public static class TestFs
{
    /// <summary>Deletes a tree even when it contains read-only files or folders (clears the attribute first, at every level).</summary>
    public static void ForceDelete(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var e in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories)) ClearReadOnly(e);
        ClearReadOnly(dir);
        Directory.Delete(dir, recursive: true);
    }

    public static void ClearReadOnly(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.ReadOnly) == 0) return;
            var n = a & ~FileAttributes.ReadOnly;
            File.SetAttributes(path, n == 0 ? FileAttributes.Normal : n);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    public static void MakeReadOnlyBottomUp(string root)
    {
        // files first, then folders from the deepest level up (a read-only folder would block changes inside it)
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.ReadOnly);
        foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
            File.SetAttributes(d, FileAttributes.ReadOnly);
        File.SetAttributes(root, FileAttributes.ReadOnly);
    }
}

