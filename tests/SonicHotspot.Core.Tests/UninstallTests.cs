using Xunit;

namespace SonicHotspot.Core.Tests;

public class UninstallTests
{
    static async Task<(TestEnv env, InstallRecord rec, Dictionary<string, string> before)> Installed()
    {
        var env = new TestEnv();
        var before = env.Snapshot();
        var rec = await env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B").Add("data/fa/new/x.txt", "C")));
        return (env, rec, before);
    }

    [Fact]
    public async Task Uninstall_restores_originals_byte_for_byte_and_cleans_up()
    {
        var (env, rec, before) = await Installed();
        using var _ = env;

        var result = await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true });

        Assert.Equal(before, env.Snapshot());
        Assert.False(Directory.Exists(env.GamePath("data/fa")));
        Assert.Equal(2, result.Restored.Count);
        Assert.Single(result.Deleted);
        Assert.Empty(result.Preserved);
        Assert.Null(env.Store.Get(env.Game.Id, "fa-test"));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
    }

    [Fact]
    public async Task Uninstall_without_confirmation_changes_nothing()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        var patched = env.Snapshot();

        Assert.Equal(ErrorCode.NotConfirmed, (await T.Fails(() => env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions()))).Code);

        Assert.Equal(patched, env.Snapshot());
        Assert.NotNull(env.Store.Get(env.Game.Id, "fa-test"));
    }

    [Fact]
    public async Task Files_changed_after_install_are_preserved_by_default()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        File.WriteAllText(env.GamePath("data/loc/fa.bin"), "game-updated-this");   // e.g. Steam update
        File.WriteAllText(env.GamePath("data/fa/new/x.txt"), "user edited");        // user edit

        var plan = await env.Uninstall.PlanAsync(rec);
        Assert.Equal(2, plan.ModifiedCount);

        var result = await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true });

        Assert.Equal("game-updated-this", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
        Assert.Equal("user edited", File.ReadAllText(env.GamePath("data/fa/new/x.txt")));
        Assert.Equal("original-font", File.ReadAllText(env.GamePath("data/font.dat"))); // untouched-by-user file restored
        Assert.Equal(2, result.Preserved.Count);
        Assert.Null(env.Store.Get(env.Game.Id, "fa-test"));
    }

    [Fact]
    public async Task Restore_modified_flag_forces_the_original_back()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        File.WriteAllText(env.GamePath("data/loc/fa.bin"), "game-updated-this");

        await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true, RestoreModifiedFiles = true });

        Assert.Equal("original-fa", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Missing_backup_blocks_uninstall_before_touching_anything()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        Directory.Delete(Path.Combine(env.Paths.BackupsDir, rec.BackupDir), true);
        var patched = env.Snapshot();

        var plan = await env.Uninstall.PlanAsync(rec);
        Assert.False(plan.CanProceed);
        Assert.Equal(ErrorCode.BackupMissing, (await T.Fails(() => env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true }))).Code);
        Assert.Equal(patched, env.Snapshot());
    }

    [Fact]
    public async Task Tampered_backup_is_never_copied_into_the_game()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        var bak = Path.Combine(env.Paths.BackupsDir, rec.BackupDir, rec.Files.First(f => f.Action == InstallAction.Replace).BackupFile!.Replace('/', Path.DirectorySeparatorChar));
        File.WriteAllText(bak, "garbage");
        var patched = env.Snapshot();

        Assert.Equal(ErrorCode.BackupMissing, (await T.Fails(() => env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true }))).Code);
        Assert.Equal(patched, env.Snapshot());

        var problems = await new BackupService(env.Paths, env.Store).VerifyAsync(rec);
        Assert.NotEmpty(problems);
    }

    [Fact]
    public async Task Interrupted_uninstall_can_simply_be_run_again()
    {
        var (env, rec, before) = await Installed();
        using var _env = env;
        // simulate: one file was already restored, the added file already deleted, then the app died
        File.Copy(Path.Combine(env.Paths.BackupsDir, rec.BackupDir, "files", "0.bak"), env.GamePath("data/loc/fa.bin"), true);
        File.Delete(env.GamePath("data/fa/new/x.txt"));

        await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true });

        Assert.Equal(before, env.Snapshot());
    }

    [Fact]
    public async Task Running_game_blocks_uninstall()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        env.Proc.Running = true;
        Assert.Equal(ErrorCode.GameRunning, (await T.Fails(() => env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true }))).Code);
    }

    [Fact]
    public async Task Removed_game_folder_can_only_be_forgotten_with_confirmation()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        Directory.Delete(env.GameDir, true);

        Assert.False((await env.Uninstall.PlanAsync(rec)).CanProceed);
        Assert.Equal(ErrorCode.NotConfirmed, T.FailsSync(() => env.Uninstall.ForgetInstall(rec, false)).Code);
        env.Uninstall.ForgetInstall(rec, true);
        Assert.Null(env.Store.Get(env.Game.Id, "fa-test"));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
    }

    [Fact]
    public async Task Backup_listing_reports_size_and_health()
    {
        var (env, rec, _) = await Installed();
        using var _env = env;
        var svc = new BackupService(env.Paths, env.Store);
        var info = Assert.Single(svc.List());
        Assert.Equal(2, info.FileCount);
        Assert.True(info.SizeBytes > 0);
        Assert.Empty(await svc.VerifyAsync(rec));
    }
}
