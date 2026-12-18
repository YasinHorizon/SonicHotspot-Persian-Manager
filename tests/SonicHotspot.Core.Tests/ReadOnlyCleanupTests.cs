using Xunit;

namespace SonicHotspot.Core.Tests;

/// <summary>
/// Regression tests for "Access to the path '0.bak' is denied" seen on Windows CI:
/// File.Copy keeps the read-only attribute, so the backup of a read-only game file is read-only too, and
/// Windows refuses to delete read-only files/folders. Every cleanup path must clear the attribute first.
/// </summary>
public class ReadOnlyCleanupTests
{
    static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "sfa-ro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    static string BuildNestedTree(string root)
    {
        var deep = Path.Combine(root, "a", "b", "c");
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "x.bin"), "x");
        File.WriteAllText(Path.Combine(root, "a", "y.bin"), "y");
        File.WriteAllText(Path.Combine(root, "top.bin"), "t");
        return deep;
    }

    [Fact]
    public void Backup_of_a_read_only_original_is_itself_read_only_precondition()
    {
        // documents the root cause: File.Copy carries the attribute over
        var d = NewDir();
        try
        {
            var src = Path.Combine(d, "orig.bin");
            File.WriteAllText(src, "o");
            File.SetAttributes(src, FileAttributes.ReadOnly);
            File.Copy(src, Path.Combine(d, "copy.bin"));
            Assert.True((File.GetAttributes(Path.Combine(d, "copy.bin")) & FileAttributes.ReadOnly) != 0);
        }
        finally { TestFs.ForceDelete(d); }
    }

    [Fact]
    public void TryDeleteDir_removes_nested_read_only_files_and_folders()
    {
        var d = NewDir();
        try
        {
            BuildNestedTree(d);
            TestFs.MakeReadOnlyBottomUp(d);

            RollbackRunner.TryDeleteDir(d);

            Assert.False(Directory.Exists(d));
        }
        finally { TestFs.ForceDelete(d); }
    }

    [Fact]
    public async Task Restore_failure_cleans_its_temp_file_even_when_the_backup_is_read_only()
    {
        var d = NewDir();
        try
        {
            var bak = Path.Combine(d, "0.bak");
            var target = Path.Combine(d, "game.bin");
            File.WriteAllText(bak, "corrupt backup");
            File.WriteAllText(target, "patched");
            File.SetAttributes(bak, FileAttributes.ReadOnly);

            var e = await T.Fails(() => RollbackRunner.RestoreFileAsync(bak, target, T.Sha("the real original")));

            Assert.Equal(ErrorCode.BackupFailed, e.Code);
            Assert.False(File.Exists(target + RollbackRunner.TempSuffix));
            Assert.Equal("patched", File.ReadAllText(target));
        }
        finally { TestFs.ForceDelete(d); }
    }

    [Fact]
    public async Task Uninstall_leaves_no_backup_residue_for_a_read_only_original()
    {
        using var env = new TestEnv();
        var f = env.GamePath("data/loc/fa.bin");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        var rec = await env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A")));

        await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true });

        Assert.False(Directory.Exists(Path.Combine(env.Paths.BackupsDir, rec.BackupDir)));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
        Assert.Equal("original-fa", File.ReadAllText(f));
    }

    [Fact]
    public async Task Failed_install_over_a_read_only_original_leaves_no_backup_residue()
    {
        using var env = new TestEnv();
        var f = env.GamePath("data/loc/fa.bin");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        env.Install.TestHookAfterFileApplied = _ => throw new IOException("disk exploded");

        var e = await T.Fails(() => env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B"))));

        Assert.Equal(ErrorCode.InstallFailed, e.Code);
        Assert.Equal("original-fa", File.ReadAllText(f));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
        Assert.Empty(Directory.GetFiles(env.Paths.JournalDir));
    }

    [Fact]
    public async Task Forgetting_an_install_removes_read_only_backups_too()
    {
        using var env = new TestEnv();
        File.SetAttributes(env.GamePath("data/loc/fa.bin"), FileAttributes.ReadOnly);
        var rec = await env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A")));

        env.Uninstall.ForgetInstall(rec, confirmed: true);

        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
        Assert.Null(env.Store.Get(env.Game.Id, "fa-test"));
    }

    [Fact]
    public void Library_copies_of_read_only_packages_are_writable_and_can_be_replaced_and_removed()
    {
        using var env = new TestEnv();
        var lib = new PatchLibrary(env.Paths.LibraryDir, env.Log);
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "x"));
        File.SetAttributes(zip, FileAttributes.ReadOnly);

        var first = lib.Import(zip);
        Assert.True((File.GetAttributes(first.PackagePath) & FileAttributes.ReadOnly) == 0);
        var second = lib.Import(zip); // same id+version again: replaces the existing copy
        Assert.Equal(first.PackagePath, second.PackagePath);
        lib.Remove(second);
        Assert.False(File.Exists(second.PackagePath));
        Assert.Empty(lib.List());
    }

    [Fact]
    public void TestEnv_dispose_removes_trees_that_contain_read_only_files_and_folders()
    {
        var env = new TestEnv();
        var root = env.Root;
        Directory.CreateDirectory(Path.Combine(env.GameDir, "data", "deep", "er"));
        File.WriteAllText(Path.Combine(env.GameDir, "data", "deep", "er", "x.bin"), "x");
        TestFs.MakeReadOnlyBottomUp(env.GameDir);

        env.Dispose();

        Assert.False(Directory.Exists(root));
    }
}
