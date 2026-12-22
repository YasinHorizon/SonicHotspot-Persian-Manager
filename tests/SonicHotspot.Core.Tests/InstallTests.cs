using Xunit;

namespace SonicHotspot.Core.Tests;

public class InstallTests
{
    [Fact]
    public async Task Successful_install_replaces_adds_backs_up_and_records()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "persian-fa").Add("data/fa/new/extra.txt", "extra"));
        var rec = await env.InstallZip(zip);

        Assert.Equal("persian-fa", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
        Assert.Equal("extra", File.ReadAllText(env.GamePath("data/fa/new/extra.txt")));
        Assert.Equal("original-font", File.ReadAllText(env.GamePath("data/font.dat"))); // untouched file

        var replaced = rec.Files.Single(f => f.Action == InstallAction.Replace);
        Assert.Equal(T.Sha("original-fa"), replaced.OriginalSha256);
        var bak = Path.Combine(env.Paths.BackupsDir, rec.BackupDir, replaced.BackupFile!.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal("original-fa", File.ReadAllText(bak));
        Assert.Contains("data/fa", rec.CreatedDirectories);
        Assert.Contains("data/fa/new", rec.CreatedDirectories);
        Assert.Equal("1.0.0", rec.GameVersionAtInstall);

        Assert.NotNull(env.Store.Get(env.Game.Id, "fa-test"));
        Assert.Empty(Directory.GetFiles(env.Paths.JournalDir));
        Assert.Empty(Directory.GetFiles(env.GameDir, "*.sfa-tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Wrong_game_is_blocked()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => { b.GameId = "sonic-other"; b.Replace("data/loc/fa.bin", "x"); });
        Assert.Equal(ErrorCode.GameMismatch, (await T.Fails(() => env.InstallZip(zip))).Code);
    }

    [Fact]
    public async Task Wrong_or_dangerous_game_folder_is_blocked()
    {
        using var env = new TestEnv();
        var empty = Path.Combine(env.Root, "empty");
        Directory.CreateDirectory(empty);
        using var pkg = PatchPackage.Open(env.Package(b => b.Replace("data/loc/fa.bin", "x")));
        Assert.Equal(ErrorCode.InvalidGameFolder, (await T.Fails(() => env.Install.InstallAsync(pkg, env.Game, empty))).Code);
        Assert.Equal(ErrorCode.InvalidGameFolder, (await T.Fails(() => env.Install.InstallAsync(pkg, env.Game, Path.Combine(env.Root, "missing")))).Code);
        Assert.Equal(ErrorCode.InvalidGameFolder, (await T.Fails(() => env.Install.InstallAsync(pkg, env.Game, Path.GetPathRoot(env.Root)!))).Code);
    }

    [Fact]
    public async Task Running_game_is_blocked()
    {
        using var env = new TestEnv();
        env.Proc.Running = true;
        var before = env.Snapshot();
        Assert.Equal(ErrorCode.GameRunning, (await T.Fails(() => env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "x"))))).Code);
        Assert.Equal(before, env.Snapshot());
    }

    [Fact]
    public async Task Incompatible_game_version_is_blocked_and_compatible_one_passes()
    {
        using var env = new TestEnv();
        env.Versions.Version = "2.0.0";
        var zip = env.Package(b => { b.CompatibleVersions.Add("1.*"); b.Replace("data/loc/fa.bin", "x"); });
        Assert.Equal(ErrorCode.Incompatible, (await T.Fails(() => env.InstallZip(zip))).Code);

        env.Versions.Version = "1.4.2";
        await env.InstallZip(zip);
        Assert.Equal("x", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Unknown_version_needs_explicit_confirmation()
    {
        using var env = new TestEnv();
        env.Versions.Version = null;
        var zip = env.Package(b => { b.CompatibleVersions.Add("1.*"); b.Replace("data/loc/fa.bin", "x"); });
        Assert.Equal(ErrorCode.Unverifiable, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.Equal("original-fa", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
        await env.InstallZip(zip, new InstallOptions { AllowUnverifiedCompatibility = true });
        Assert.Equal("x", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Universal_wildcard_does_not_prove_compatibility_without_original_hashes()
    {
        using var env = new TestEnv();
        env.Versions.Version = "1.4.2";
        var zip = env.Package(b => { b.CompatibleVersions.Add("*"); b.Replace("data/loc/fa.bin", "x"); });

        var e = await T.Fails(() => env.InstallZip(zip));
        Assert.Equal(ErrorCode.Unverifiable, e.Code);
        Assert.Equal("original-fa", File.ReadAllText(env.GamePath("data/loc/fa.bin")));

        await env.InstallZip(zip, new InstallOptions { AllowUnverifiedCompatibility = true });
        Assert.Equal("x", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Specific_compatible_version_pattern_proves_compatibility_when_it_matches()
    {
        using var env = new TestEnv();
        env.Versions.Version = "1.4.2";
        var zip = env.Package(b => { b.CompatibleVersions.Add("1.*"); b.Replace("data/loc/fa.bin", "x"); });

        await env.InstallZip(zip);
        Assert.Equal("x", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Original_hash_check_proves_compatibility_even_without_version()
    {
        using var env = new TestEnv();
        env.Versions.Version = null;
        var ok = env.Package(b => { b.CompatibleVersions.Add("1.*"); b.Replace("data/loc/fa.bin", "x", T.Sha("original-fa")); });
        await env.InstallZip(ok); // no confirmation needed: file hashes prove it
        Assert.Equal("x", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Original_hash_mismatch_is_blocked()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "x", T.Sha("some other game build")));
        var before = env.Snapshot();
        Assert.Equal(ErrorCode.Incompatible, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.Equal(before, env.Snapshot());
    }

    [Fact]
    public async Task Missing_original_file_and_missing_required_file_are_blocked()
    {
        using var env = new TestEnv();
        Assert.Equal(ErrorCode.MissingFile, (await T.Fails(() => env.InstallZip(env.Package(b => b.Replace("data/not-there.bin", "x"))))).Code);
        var e = await T.Fails(() => env.InstallZip(env.Package(b => { b.Required.Add("engine/core.pak"); b.Replace("data/loc/fa.bin", "x"); })));
        Assert.Equal(ErrorCode.Incompatible, e.Code);
    }

    [Fact]
    public async Task Existing_file_cannot_be_overwritten_by_add()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Add("data/font.dat", "x"));
        Assert.Equal(ErrorCode.Conflict, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.Equal("original-font", File.ReadAllText(env.GamePath("data/font.dat")));
    }

    [Fact]
    public async Task Second_patch_cannot_take_over_files_of_the_first_and_reinstall_is_blocked()
    {
        using var env = new TestEnv();
        var a = env.Package(b => b.Replace("data/loc/fa.bin", "A"));
        await env.InstallZip(a);
        var other = env.Package(b => { b.Id = "other-patch"; b.Name = "دیگر"; b.Replace("data/loc/fa.bin", "B"); });
        Assert.Equal(ErrorCode.Conflict, (await T.Fails(() => env.InstallZip(other))).Code);
        Assert.Equal(ErrorCode.AlreadyInstalled, (await T.Fails(() => env.InstallZip(a))).Code);
        Assert.Equal("A", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Executable_content_needs_explicit_confirmation()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Add("mods/hook.dll", "MZ-binary"));
        Assert.Equal(ErrorCode.ExecutableContent, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.False(File.Exists(env.GamePath("mods/hook.dll")));
        await env.InstallZip(zip, new InstallOptions { AllowExecutableContent = true });
        Assert.True(File.Exists(env.GamePath("mods/hook.dll")));
    }

    [Fact]
    public async Task Cancelling_mid_install_rolls_everything_back()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B").Add("data/fa/x.txt", "C"));
        var before = env.Snapshot();
        using var cts = new CancellationTokenSource();
        env.Install.TestHookAfterFileApplied = _ => { cts.Cancel(); return Task.CompletedTask; };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => env.InstallZip(zip, null, cts.Token));

        Assert.Equal(before, env.Snapshot());
        Assert.False(Directory.Exists(env.GamePath("data/fa")));
        Assert.Null(env.Store.Get(env.Game.Id, "fa-test"));
        Assert.Empty(Directory.GetFiles(env.Paths.JournalDir));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
    }

    [Fact]
    public async Task Io_failure_mid_install_rolls_everything_back()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B"));
        var before = env.Snapshot();
        env.Install.TestHookAfterFileApplied = _ => throw new IOException("disk exploded");

        var e = await T.Fails(() => env.InstallZip(zip));
        Assert.Equal(ErrorCode.InstallFailed, e.Code);
        Assert.Equal(before, env.Snapshot());
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
    }

    [Fact]
    public async Task Crash_mid_install_is_repaired_on_next_start()
    {
        using var env = new TestEnv();
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B").Add("data/fa/x.txt", "C"));
        var before = env.Snapshot();
        env.Install.TestHookAfterFileApplied = _ => throw new SimulatedCrashException();

        await Assert.ThrowsAsync<SimulatedCrashException>(() => env.InstallZip(zip));
        // the process "died": journal and half-patched files are still there
        Assert.Single(Directory.GetFiles(env.Paths.JournalDir));
        Assert.NotEqual(before, env.Snapshot());

        // "restart": fresh service objects, same disk
        var recovery = new RecoveryService(env.Paths, new InstallStore(env.Paths.InstallsDir), env.Log);
        var report = await recovery.RecoverAsync();

        Assert.Equal(1, report.RolledBack);
        Assert.Empty(report.Problems);
        Assert.Equal(before, env.Snapshot());
        Assert.False(Directory.Exists(env.GamePath("data/fa")));
        Assert.Empty(Directory.GetFiles(env.Paths.JournalDir));
        Assert.Equal(0, env.FilesIn(env.Paths.BackupsDir));
        Assert.Empty(Directory.GetFiles(env.GameDir, "*.sfa-tmp", SearchOption.AllDirectories));

        // and the same install works afterwards
        env.Install.TestHookAfterFileApplied = null;
        await env.InstallZip(zip);
        Assert.Equal("A", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Leftover_journal_of_a_finished_install_does_not_roll_it_back()
    {
        using var env = new TestEnv();
        var rec = await env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A")));
        var stale = new TransactionJournal
        {
            TransactionId = rec.InstallId, GameId = rec.GameId, PatchId = rec.PatchId, GamePath = rec.GamePath, BackupDir = rec.BackupDir,
            Started = DateTimeOffset.Now,
            Entries = rec.Files.Select(f => new JournalEntry { Target = f.Target, Action = f.Action, NewSha256 = f.InstalledSha256, OriginalSha256 = f.OriginalSha256, BackupFile = f.BackupFile }).ToList(),
        };
        JsonStore.Save(Path.Combine(env.Paths.JournalDir, rec.InstallId + ".json"), stale);

        var report = await new RecoveryService(env.Paths, env.Store, env.Log).RecoverAsync();

        Assert.Equal(1, report.AlreadyCompleted);
        Assert.Equal(0, report.RolledBack);
        Assert.Equal("A", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
        Assert.NotNull(env.Store.Get(env.Game.Id, "fa-test"));
    }

    [Fact]
    public async Task Corrupt_journal_is_set_aside_instead_of_crashing_startup()
    {
        using var env = new TestEnv();
        File.WriteAllText(Path.Combine(env.Paths.JournalDir, "broken.json"), "{ nope");
        var report = await new RecoveryService(env.Paths, env.Store, env.Log).RecoverAsync();
        Assert.Single(report.Problems);
        Assert.True(File.Exists(Path.Combine(env.Paths.JournalDir, "broken.json.corrupt")));
    }

    [Fact]
    public async Task Two_operations_on_the_same_game_cannot_overlap()
    {
        using var env = new TestEnv();
        using var held = OperationLock.Acquire(env.Paths.LockFor(env.Game.Id));
        var zip = env.Package(b => b.Replace("data/loc/fa.bin", "x"));
        Assert.Equal(ErrorCode.Busy, (await T.Fails(() => env.InstallZip(zip))).Code);
        Assert.Equal("original-fa", File.ReadAllText(env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Read_only_target_is_replaced_and_restored_correctly()
    {
        using var env = new TestEnv();
        var f = env.GamePath("data/loc/fa.bin");
        File.SetAttributes(f, FileAttributes.ReadOnly);
        var rec = await env.InstallZip(env.Package(b => b.Replace("data/loc/fa.bin", "A")));
        Assert.Equal("A", File.ReadAllText(f));
        await env.Uninstall.UninstallAsync(rec, env.Game, new UninstallOptions { Confirmed = true });
        Assert.Equal("original-fa", File.ReadAllText(f));
    }
}
