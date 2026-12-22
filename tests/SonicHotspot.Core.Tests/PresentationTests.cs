using System.Net;
using System.Text;
using System.Text.Json;
using SonicHotspot.Presentation;
using Xunit;

namespace SonicHotspot.Core.Tests;

sealed class FakeDialogs : IDialogService
{
    public List<(string Title, string Message, MessageKind Kind, IReadOnlyList<string>? Details)> Messages { get; } = new();
    public List<string> Confirms { get; } = new();
    public Func<string, bool> Answer { get; set; } = _ => true;
    public string? FolderToPick { get; set; }
    public string? FileToPick { get; set; }

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, IReadOnlyList<string>? details = null) =>
        Messages.Add((title, message, kind, details));

    public bool Confirm(string title, string message, string confirmText = "تأیید", string cancelText = "انصراف", bool danger = false, IReadOnlyList<string>? details = null)
    {
        Confirms.Add(title);
        return Answer(title);
    }

    public string? PickFolder(string title) => FolderToPick;
    public string? PickFile(string title, string filter) => FileToPick;
}

sealed class FakeShell : IShellService
{
    public List<string> Opened { get; } = new();
    public string? Copied { get; private set; }
    public void OpenFolder(string path) => Opened.Add(path);
    public void RevealFile(string path) => Opened.Add(path);
    public void OpenUrl(string url) => Opened.Add(url);
    public void CopyText(string text) => Copied = text;
}

sealed class UiEnv : IDisposable
{
    public TestEnv Env { get; } = new();
    public ManagerService Svc { get; }
    public FakeDialogs Dialogs { get; } = new();
    public FakeShell Shell { get; } = new();
    public MainViewModel Main { get; }

    public UiEnv(LocatorSources? sources = null, Func<HttpRequestMessage, HttpResponseMessage>? http = null)
    {
        File.WriteAllText(Path.Combine(Env.Paths.UserGamesDir, "test.json"),
            "{ \"id\": \"sonic-test\", \"name\": \"Sonic Test\", \"nameFa\": \"سونیک تست\", \"executableNames\": [\"SonicTest.exe\"], \"steamNames\": [\"Sonic Test\"] }");
        Svc = new ManagerService(Env.Paths, "1.0.0", new ManagerServiceOptions
        {
            Process = Env.Proc, Versions = Env.Versions,
            Sources = sources ?? new LocatorSources(),
            HttpHandler = new FakeHandler(http ?? (_ => new HttpResponseMessage(HttpStatusCode.NotFound))),
        });
        Main = new MainViewModel(Svc, Dialogs, Shell);
    }

    public void SetGamePath() => Assert.True(Svc.SetGamePath("sonic-test", Env.GameDir).IsValid);

    public async Task<PatchItemViewModel> ImportAndShow(Action<PackageBuilder> customize)
    {
        Dialogs.FileToPick = Env.Package(customize);
        await Main.Available.ImportCommand.ExecuteAsync();
        return Main.Available.Items.Single(i => i.Offer.GameId == "sonic-test");
    }

    public void Dispose() => Env.Dispose();
}

public class PresentationTests
{
    [Fact]
    public async Task Remote_patch_can_be_downloaded_without_a_game_path_or_touching_game_files()
    {
        byte[] packageBytes;
        using (var source = new TestEnv())
        {
            var packagePath = source.Package(b => b.Replace("data/loc/fa.bin", "remote-content"), "remote.zip");
            packageBytes = File.ReadAllBytes(packagePath);
        }

        var sha = T.Sha(packageBytes);
        const string repo = "someone/patches";
        const string indexUrl = "https://github.com/someone/patches/releases/download/v1.0.0/patches.json";
        const string packageUrl = "https://github.com/someone/patches/releases/download/v1.0.0/fa-test-1.0.0.zip";

        using var ui = new UiEnv(http: request =>
        {
            var url = request.RequestUri!.ToString();
            if (url.StartsWith("https://api.github.com/repos/" + repo + "/releases", StringComparison.Ordinal))
            {
                var releases = new object[]
                {
                    new
                    {
                        tag_name = "v1.0.0",
                        draft = false,
                        prerelease = false,
                        assets = new object[]
                        {
                            new { name = "patches.json", size = 128, browser_download_url = indexUrl },
                            new { name = "fa-test-1.0.0.zip", size = packageBytes.Length, browser_download_url = packageUrl },
                        },
                    },
                };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(releases), Encoding.UTF8, "application/json"),
                };
            }

            if (url == indexUrl)
            {
                var index = new
                {
                    schemaVersion = 1,
                    patches = new object[]
                    {
                        new
                        {
                            id = "fa-test",
                            name = "فارسی‌ساز آزمایشی",
                            gameId = "sonic-test",
                            version = "1.0.0",
                            compatibleGameVersions = new[] { "*" },
                            description = "بسته آزمایشی آنلاین",
                            asset = "fa-test-1.0.0.zip",
                            sha256 = sha,
                            size = packageBytes.Length,
                        },
                    },
                };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(index), Encoding.UTF8, "application/json"),
                };
            }

            if (url == packageUrl)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(packageBytes) };

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        ui.Svc.Settings.Current.PatchRepository = repo;
        ui.Svc.Settings.Save();
        var originalGameFiles = ui.Env.Snapshot();

        await ui.Main.Available.RefreshOnlineCommand.ExecuteAsync();

        var remote = Assert.Single(ui.Main.Available.Items);
        Assert.True(remote.CanDownload);
        Assert.False(remote.CanInstall);
        Assert.Null(ui.Svc.Registry.Get("sonic-test"));

        await remote.DownloadCommand.ExecuteAsync();

        var downloaded = Assert.Single(ui.Svc.Library.List());
        Assert.Equal("fa-test", downloaded.Manifest.Id);
        Assert.Equal("1.0.0", downloaded.Manifest.Version);
        Assert.StartsWith("github:", downloaded.Source);
        Assert.Equal(originalGameFiles.OrderBy(x => x.Key), ui.Env.Snapshot().OrderBy(x => x.Key));
        Assert.Contains(ui.Dialogs.Messages, message => message.Kind == MessageKind.Success);

        var local = Assert.Single(ui.Main.Available.Items);
        Assert.False(local.CanDownload);
        Assert.True(local.CanInstall);
        Assert.Equal("کتابخانه محلی", local.SourceText);
    }

    [Fact]
    public async Task Detect_finds_game_in_steam_and_configures_the_path()
    {
        var root = Path.Combine(Path.GetTempPath(), "sfa-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            var game = Path.Combine(root, "steamapps", "common", "TestDir");
            Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, "SonicTest.exe"), "exe");
            File.WriteAllText(Path.Combine(root, "steamapps", "appmanifest_1.acf"), "\"AppState\" { \"appid\" \"1\" \"name\" \"Sonic Test\" \"installdir\" \"TestDir\" }");
            using var ui = new UiEnv(new LocatorSources { SteamRoots = { root } });

            await ui.Main.Games.DetectAsync();

            Assert.Equal(Path.GetFullPath(game), ui.Svc.Registry.Get("sonic-test"));
            Assert.Equal("جست‌وجو تمام شد", ui.Dialogs.Messages.Last().Title);
            var card = ui.Main.Games.Visible.Single(c => c.Game.Id == "sonic-test");
            Assert.Equal("ready", card.StateKey);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task Detect_without_results_explains_manual_selection()
    {
        using var ui = new UiEnv();
        await ui.Main.Games.DetectAsync();
        Assert.Equal("بازی‌ای پیدا نشد", ui.Dialogs.Messages.Last().Title);
    }

    [Fact]
    public async Task Game_search_filters_cards_and_manual_folder_is_validated()
    {
        using var ui = new UiEnv();
        await ui.Main.Games.OnShownAsync();
        ui.Main.Games.Search = "سونیک تست";
        Assert.Single(ui.Main.Games.Visible);
        ui.Main.Games.Search = "zzzz";
        Assert.True(ui.Main.Games.IsEmptyResult);
        ui.Main.Games.Search = "";

        await ui.Main.Games.Visible.Single(c => c.Game.Id == "sonic-test").ManageCommand.ExecuteAsync();
        var detail = ui.Main.Games.Detail!;
        ui.Dialogs.FolderToPick = ui.Env.Root; // no executable inside
        await detail.BrowseCommand.ExecuteAsync();
        Assert.Equal(MessageKind.Warning, ui.Dialogs.Messages.Last().Kind);
        Assert.Null(ui.Svc.Registry.Get("sonic-test"));

        ui.Dialogs.FolderToPick = ui.Env.GameDir;
        await detail.BrowseCommand.ExecuteAsync();
        Assert.Equal(Path.GetFullPath(ui.Env.GameDir), ui.Svc.Registry.Get("sonic-test"));
        Assert.Equal("ready", detail.StateKey);
        Assert.True(detail.HasPath);
    }

    [Fact]
    public async Task Full_install_and_uninstall_through_the_view_models()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var before = ui.Env.Snapshot();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian").Add("data/fa/extra.txt", "x"));
        Assert.True(item.CanInstall);
        Assert.Equal("نصب نشده", item.StatusText);

        await item.InstallCommand.ExecuteAsync();

        Assert.Equal("persian", File.ReadAllText(ui.Env.GamePath("data/loc/fa.bin")));
        Assert.Equal("نصب انجام شد", ui.Dialogs.Messages.Last().Title);
        Assert.Contains("نصب فارسی‌ساز", ui.Dialogs.Confirms);
        item = ui.Main.Available.Items.Single();
        Assert.Equal("installed", item.StateKey);
        Assert.True(item.CanUninstall);

        await ui.Main.Installed.OnShownAsync();
        var inst = Assert.Single(ui.Main.Installed.Items);
        await ui.Main.Backups.OnShownAsync();
        Assert.Single(ui.Main.Backups.Items);
        await ui.Main.Dashboard.OnShownAsync();
        Assert.Equal(1, ui.Main.Dashboard.InstalledCount);
        Assert.Equal(1, ui.Main.Dashboard.GamesReady);

        await inst.UninstallCommand.ExecuteAsync();

        Assert.Equal(before, ui.Env.Snapshot());
        Assert.Empty(ui.Main.Installed.Items);
        Assert.Equal("حذف انجام شد", ui.Dialogs.Messages.Last().Title);
    }

    [Fact]
    public async Task Declining_the_confirmation_changes_nothing()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var before = ui.Env.Snapshot();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        ui.Dialogs.Answer = _ => false;

        await item.InstallCommand.ExecuteAsync();

        Assert.Equal(before, ui.Env.Snapshot());
        Assert.Null(ui.Svc.Store.Get("sonic-test", "fa-test"));
        Assert.DoesNotContain(ui.Dialogs.Messages, m => m.Kind == MessageKind.Success);
    }

    [Fact]
    public async Task Install_without_game_path_asks_the_user_to_set_it()
    {
        using var ui = new UiEnv();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        await item.InstallCommand.ExecuteAsync();
        Assert.Equal("مسیر بازی مشخص نیست", ui.Dialogs.Messages.Last().Title);
        Assert.Equal("original-fa", File.ReadAllText(ui.Env.GamePath("data/loc/fa.bin")));
    }

    [Fact]
    public async Task Incompatible_version_is_explained_before_anything_is_touched()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        ui.Env.Versions.Version = "2.0.0";
        var before = ui.Env.Snapshot();
        var item = await ui.ImportAndShow(b => { b.CompatibleVersions.Add("1.*"); b.Replace("data/loc/fa.bin", "persian"); });

        await item.InstallCommand.ExecuteAsync();

        Assert.Equal("نصب ممکن نیست", ui.Dialogs.Messages.Last().Title);
        Assert.Equal(MessageKind.Error, ui.Dialogs.Messages.Last().Kind);
        Assert.Equal(before, ui.Env.Snapshot());
        Assert.Empty(ui.Dialogs.Confirms);
    }

    [Fact]
    public async Task Package_with_executable_content_needs_a_second_explicit_confirmation()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var item = await ui.ImportAndShow(b => b.Add("mods/hook.dll", "MZ"));
        ui.Dialogs.Answer = t => !t.StartsWith("هشدار");

        await item.InstallCommand.ExecuteAsync();
        Assert.False(File.Exists(ui.Env.GamePath("mods/hook.dll")));

        ui.Dialogs.Answer = _ => true;
        await ui.Main.Available.ReloadAsync();
        await ui.Main.Available.Items.Single().InstallCommand.ExecuteAsync();
        Assert.True(File.Exists(ui.Env.GamePath("mods/hook.dll")));
    }

    [Fact]
    public async Task Update_replaces_the_old_version_and_uninstall_still_restores_the_true_original()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var before = ui.Env.Snapshot();
        var v1 = await ui.ImportAndShow(b => { b.Version = "1.0.0"; b.Replace("data/loc/fa.bin", "v1-content"); });
        await v1.InstallCommand.ExecuteAsync();

        await ui.ImportAndShow(b => { b.Version = "2.0.0"; b.Replace("data/loc/fa.bin", "v2-content"); });
        var item = ui.Main.Available.Items.Single();
        Assert.Equal(PatchState.UpdateAvailable, item.Offer.State);
        Assert.True(item.CanUpdate);

        await item.UpdateCommand.ExecuteAsync();

        Assert.Equal("v2-content", File.ReadAllText(ui.Env.GamePath("data/loc/fa.bin")));
        Assert.Equal("2.0.0", ui.Svc.Store.Get("sonic-test", "fa-test")!.PatchVersion);

        await ui.Main.Installed.OnShownAsync();
        await ui.Main.Installed.Items.Single().UninstallCommand.ExecuteAsync();
        Assert.Equal(before, ui.Env.Snapshot());
    }

    [Fact]
    public async Task Removing_from_library_never_touches_installed_patches()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        Assert.True(item.CanRemoveFromLibrary);
        await item.RemoveCommand.ExecuteAsync();
        Assert.Empty(ui.Main.Available.Items);

        item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        await item.InstallCommand.ExecuteAsync();
        Assert.False(ui.Main.Available.Items.Single().CanRemoveFromLibrary);
    }

    [Fact]
    public async Task Operation_host_reports_failures_cancellation_and_stays_usable()
    {
        using var ui = new UiEnv();
        var host = ui.Main.Host;

        Assert.False(await host.RunAsync("آزمایش", (p, ct) => throw new SonicException(ErrorCode.Network, "قطع شد")));
        Assert.Equal(MessageKind.Error, ui.Dialogs.Messages.Last().Kind);
        Assert.Equal("قطع شد", ui.Dialogs.Messages.Last().Message);
        Assert.False(host.IsBusy);

        Assert.False(await host.RunAsync("آزمایش", (p, ct) => throw new InvalidOperationException("boom")));
        Assert.Equal("خطای غیرمنتظره", ui.Dialogs.Messages.Last().Title);

        Assert.False(await host.RunAsync("آزمایش", (p, ct) => throw new OperationCanceledException()));
        Assert.Equal("لغو شد", ui.Dialogs.Messages.Last().Title);

        Assert.True(await host.RunAsync("آزمایش", (p, ct) => Task.CompletedTask));
        Assert.Contains(ui.Svc.Log.Recent(100, true), e => e.Message.Contains("boom") || (e.Details?.Contains("boom") ?? false));
    }

    [Fact]
    public async Task Commands_are_disabled_while_an_operation_runs_and_second_run_is_refused()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        var gate = new TaskCompletionSource();
        var running = ui.Main.Host.RunAsync("طولانی", async (p, ct) => await gate.Task);

        Assert.True(ui.Main.Host.IsBusy);
        Assert.False(item.InstallCommand.CanExecute(null));
        Assert.False(await ui.Main.Host.RunAsync("دوم", (p, ct) => Task.CompletedTask));

        gate.SetResult();
        Assert.True(await running);
        Assert.True(item.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task Settings_are_validated_saved_and_theme_change_is_announced()
    {
        using var ui = new UiEnv();
        var s = ui.Main.Settings;
        string? theme = null;
        s.ThemeChanged += t => theme = t;

        s.PatchRepository = "not a repo";
        s.SaveCommand.Execute(null);
        Assert.True(s.HasError);
        Assert.Null(ui.Svc.Settings.Current.PatchRepository);

        s.PatchRepository = "someone/patches";
        s.AppRepository = "someone/app";
        s.IncludePrereleases = true;
        s.IsDarkTheme = false;
        s.SaveCommand.Execute(null);
        Assert.False(s.HasError);
        Assert.Equal("light", theme);

        var reloaded = new SettingsStore(ui.Env.Paths.SettingsFile).Current;
        Assert.Equal("someone/patches", reloaded.PatchRepository);
        Assert.Equal("someone/app", reloaded.AppRepository);
        Assert.True(reloaded.IncludePrereleases);
        Assert.Equal("light", reloaded.Theme);
        await s.OnShownAsync();
        Assert.Equal("someone/patches", s.PatchRepository);
    }

    [Fact]
    public async Task Startup_repairs_an_interrupted_install_and_tells_the_user()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var before = ui.Env.Snapshot();
        var zip = ui.Env.Package(b => b.Replace("data/loc/fa.bin", "A").Add("data/fa/x.txt", "B"));
        ui.Env.Install.TestHookAfterFileApplied = _ => throw new SimulatedCrashException();
        await Assert.ThrowsAsync<SimulatedCrashException>(() => ui.Env.InstallZip(zip));
        Assert.NotEqual(before, ui.Env.Snapshot());

        await ui.Main.InitializeAsync();

        Assert.Equal(before, ui.Env.Snapshot());
        Assert.Equal("بازیابی پس از بسته‌شدن ناگهانی", ui.Dialogs.Messages.First().Title);
        Assert.True(ui.Main.Dashboard.HasNote);
        Assert.Equal("dashboard", ui.Main.Current.Key);
    }

    [Fact]
    public async Task Backup_page_detects_a_damaged_backup()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        await item.InstallCommand.ExecuteAsync();
        await ui.Main.Backups.OnShownAsync();
        var backup = ui.Main.Backups.Items.Single();
        await backup.VerifyCommand.ExecuteAsync();
        Assert.Equal("ok", backup.HealthKey);

        var rec = ui.Svc.Store.ListAll().Single();
        File.WriteAllText(Path.Combine(ui.Env.Paths.BackupsDir, rec.BackupDir, "files", "0.bak"), "damaged");
        await backup.VerifyCommand.ExecuteAsync();
        Assert.Equal("bad", backup.HealthKey);
        Assert.Equal(MessageKind.Error, ui.Dialogs.Messages.Last().Kind);
    }

    [Fact]
    public async Task Forgetting_a_game_path_is_blocked_while_a_patch_is_installed()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "persian"));
        await item.InstallCommand.ExecuteAsync();
        await ui.Main.Games.OnShownAsync();
        await ui.Main.Games.Visible.Single(c => c.Game.Id == "sonic-test").ManageCommand.ExecuteAsync();
        await ui.Main.Games.Detail!.ForgetPathCommand.ExecuteAsync();
        Assert.NotNull(ui.Svc.Registry.Get("sonic-test"));
        Assert.Equal(MessageKind.Warning, ui.Dialogs.Messages.Last().Kind);
    }

    [Fact]
    public async Task Update_page_checks_release_and_only_downloads_with_a_published_hash()
    {
        var setup = Encoding.UTF8.GetBytes("installer");
        using var ui = new UiEnv(http: req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://api.github.com/"))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new object[]
                    {
                        new { tag_name = "v2.0.0", draft = false, prerelease = false, body = "notes", assets = new object[] {
                            new { name = "App-2.0.0-setup.exe", size = setup.Length, digest = "sha256:" + T.Sha(setup), browser_download_url = "https://github.com/o/r/releases/download/v2.0.0/App-2.0.0-setup.exe" } } },
                    })),
                };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(setup) };
        });
        ui.Svc.Settings.Current.AppRepository = "o/r";

        await ui.Main.Updates.CheckAsync(silent: false);
        Assert.True(ui.Main.Updates.HasUpdate);
        Assert.Equal("2.0.0", ui.Main.Updates.LatestVersion);
        Assert.False(ui.Main.Updates.CanDownloadPortable);
        Assert.True(ui.Main.Updates.CanDownloadInstaller);

        await ui.Main.Updates.DownloadInstallerCommand.ExecuteAsync();
        Assert.True(ui.Main.Updates.HasDownloaded);
        Assert.Equal(setup, File.ReadAllBytes(ui.Main.Updates.DownloadedPath!));
        ui.Main.Updates.RevealCommand.Execute(null); // reveals only; never launches the file
        Assert.Contains(ui.Main.Updates.DownloadedPath!, ui.Shell.Opened);
    }

    [Fact]
    public async Task Update_check_without_configured_repo_explains_what_is_missing()
    {
        using var ui = new UiEnv();
        await ui.Main.Updates.CheckAsync(silent: false);
        Assert.Equal(MessageKind.Error, ui.Dialogs.Messages.Last().Kind);
        Assert.Contains("مخزن", ui.Dialogs.Messages.Last().Message);
        await ui.Main.Updates.CheckAsync(silent: true); // startup variant never shows a dialog
        Assert.Single(ui.Dialogs.Messages);
    }

    [Fact]
    public async Task Log_page_lists_problems_and_copies_them()
    {
        using var ui = new UiEnv();
        await ui.Main.Host.RunAsync("آزمایش", (p, ct) => throw new SonicException(ErrorCode.Network, "خطای آزمایشی"));
        await ui.Main.Log.OnShownAsync();
        Assert.Contains(ui.Main.Log.Entries, e => e.Message.Contains("خطای آزمایشی"));
        ui.Main.Log.CopyCommand.Execute(null);
        Assert.Contains("خطای آزمایشی", ui.Shell.Copied);
    }

    [Fact]
    public async Task Navigation_loads_every_page_without_errors()
    {
        using var ui = new UiEnv();
        foreach (var p in ui.Main.Pages) await ui.Main.NavigateAsync(p.Key);
        Assert.Equal(9, ui.Main.Pages.Count);
        Assert.Equal("about", ui.Main.Current.Key);
        Assert.Empty(ui.Dialogs.Messages);
    }
}

public class PermissionTests
{
    [Fact]
    public async Task Missing_write_permission_during_install_is_explained_and_rolled_back()
    {
        using var ui = new UiEnv();
        ui.SetGamePath();
        var before = ui.Env.Snapshot();
        var item = await ui.ImportAndShow(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B"));
        ui.Env.Install.TestHookAfterFileApplied = _ => throw new UnauthorizedAccessException("denied");
        // the view-model path uses its own engine, so exercise the engine directly with the same files
        var zip = ui.Env.Package(b => b.Replace("data/loc/fa.bin", "A").Replace("data/font.dat", "B"), "perm.zip");
        var e = await T.Fails(() => ui.Env.InstallZip(zip));
        Assert.Equal(ErrorCode.InstallFailed, e.Code);
        Assert.Contains("Run as administrator", e.Message);
        Assert.Equal(before, ui.Env.Snapshot());
        Assert.NotNull(item);
    }

    [Fact]
    public async Task Host_translates_permission_and_file_in_use_errors()
    {
        using var ui = new UiEnv();
        Assert.False(await ui.Main.Host.RunAsync("آزمایش", (p, ct) => throw new UnauthorizedAccessException("denied")));
        Assert.Equal(OperationHost.AccessDeniedHelp, ui.Dialogs.Messages.Last().Message);
        Assert.False(await ui.Main.Host.RunAsync("آزمایش", (p, ct) => throw new IOException("in use")));
        Assert.Equal("خطای فایل", ui.Dialogs.Messages.Last().Title);
    }
}
