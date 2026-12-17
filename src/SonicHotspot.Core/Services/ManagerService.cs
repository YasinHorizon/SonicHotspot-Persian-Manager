namespace SonicHotspot.Core;

public sealed class ManagerServiceOptions
{
    public IProcessChecker? Process { get; init; }
    public IGameVersionReader? Versions { get; init; }
    public LocatorSources? Sources { get; init; }
    public HttpMessageHandler? HttpHandler { get; init; }
}

public enum PatchState { NotInstalled, Installed, UpdateAvailable }

public sealed record GameState(GameDefinition Game, string? Path, GameValidation? Validation, int InstalledCount)
{
    public bool IsReady => Validation is { IsValid: true };
}

/// <summary>One patch (id) for one game, merged from the local library, the last online listing and the install records.</summary>
public sealed record PatchOffer(
    string GameId, string PatchId, string Name, string LatestVersion,
    string? Description, string? Author, DateOnly? ReleaseDate, long SizeBytes,
    LibraryEntry? Local, RemotePatch? Remote, InstallRecord? Installed, PatchState State)
{
    public bool NeedsDownload => Remote is not null;
    public bool IsAvailable => Local is not null || Remote is not null;
}

public sealed record DetectSummary(int Found, int NewlyConfigured, int AlreadyConfigured);

/// <summary>
/// Single entry point used by the UI layer. Wires every Core component together; contains no UI code
/// and no rules of its own beyond orchestration.
/// </summary>
public sealed class ManagerService
{
    public AppPaths Paths { get; }
    public OperationLog Log { get; }
    public SettingsStore Settings { get; }
    public GameCatalog Catalog { get; }
    public GameRegistry Registry { get; }
    public InstallStore Store { get; }
    public PatchLibrary Library { get; }
    public RecoveryService Recovery { get; }
    public BackupService Backups { get; }
    public string AppVersion { get; }

    readonly InstallEngine _installer;
    readonly UninstallEngine _uninstaller;
    readonly GameValidator _validator;
    readonly GameLocator _locator;
    readonly GitHubClient _gh;
    readonly Downloader _dl;
    readonly PatchRepositoryClient _repo;
    readonly AppUpdateChecker _updates;
    IReadOnlyList<RemotePatch> _remote = Array.Empty<RemotePatch>();

    public IReadOnlyList<RemotePatch> RemoteCache => _remote;

    public ManagerService(AppPaths paths, string appVersion, ManagerServiceOptions? o = null)
    {
        o ??= new ManagerServiceOptions();
        Paths = paths;
        Paths.EnsureCreated();
        AppVersion = appVersion;
        Log = new OperationLog(paths.LogsDir);
        Settings = new SettingsStore(paths.SettingsFile);
        Catalog = GameCatalog.Load(paths.UserGamesDir, Log);
        Registry = new GameRegistry(paths.GameRegistryFile);
        Store = new InstallStore(paths.InstallsDir);
        Library = new PatchLibrary(paths.LibraryDir, Log);
        Recovery = new RecoveryService(paths, Store, Log);
        Backups = new BackupService(paths, Store);
        _validator = new GameValidator(o.Versions);
        _installer = new InstallEngine(paths, Store, Log, o.Process, o.Versions);
        _uninstaller = new UninstallEngine(paths, Store, Log, o.Process);
        _locator = new GameLocator(o.Sources ?? LocatorSources.FromSystem(), _validator, Log);
        var http = GitHubClient.CreateHttpClient(appVersion, o.HttpHandler);
        _gh = new GitHubClient(http);
        _dl = new Downloader(http);
        _repo = new PatchRepositoryClient(_gh, _dl, Log);
        _updates = new AppUpdateChecker(_gh, _dl);
    }

    // ---------- games ----------

    public GameDefinition RequireGame(string gameId) =>
        Catalog.Find(gameId) ?? throw new SonicException(ErrorCode.InvalidGameFolder, $"بازی «{gameId}» در فهرست بازی‌ها نیست.");

    public GameState GetGameState(GameDefinition g)
    {
        var path = Registry.Get(g.Id);
        var validation = path is null ? null : _validator.Validate(g, path);
        return new GameState(g, path, validation, Store.ListForGame(g.Id).Count);
    }

    public IReadOnlyList<GameState> GetGameStates() => Catalog.Games.Select(GetGameState).ToList();

    public GameValidation SetGamePath(string gameId, string folder)
    {
        var g = RequireGame(gameId);
        var v = _validator.Validate(g, folder);
        if (v.IsValid)
        {
            Registry.Set(gameId, folder);
            Log.Info($"مسیر بازی «{g.Name}» تنظیم شد: {folder}");
        }
        return v;
    }

    public void ForgetGamePath(string gameId)
    {
        if (Store.ListForGame(gameId).Count > 0)
            throw new SonicException(ErrorCode.Conflict, "برای این بازی فارسی‌ساز نصب‌شده وجود دارد؛ ابتدا آن را حذف کنید.");
        Registry.Remove(gameId);
    }

    public IReadOnlyList<DetectedGame> DetectGames(string? onlyGameId = null) =>
        _locator.Detect(onlyGameId is null ? Catalog.Games : Catalog.Games.Where(g => g.Id == onlyGameId));

    /// <summary>Saves detected folders for games that have no valid path yet. Never overwrites a working manual choice.</summary>
    public DetectSummary ApplyDetected(IEnumerable<DetectedGame> detected)
    {
        int found = 0, added = 0, already = 0;
        foreach (var d in detected.GroupBy(x => x.Game.Id).Select(g => g.First()))
        {
            found++;
            var cur = Registry.Get(d.Game.Id);
            if (cur is not null && _validator.Validate(d.Game, cur).IsValid) { already++; continue; }
            Registry.Set(d.Game.Id, d.Folder);
            added++;
            Log.Info($"بازی «{d.Game.Name}» در {d.Store} پیدا شد: {d.Folder}");
        }
        return new DetectSummary(found, added, already);
    }

    // ---------- patches ----------

    public LibraryEntry ImportPackage(string zipPath) => Library.Import(zipPath);

    /// <summary>Merged list of every known patch. Opens package files; call off the UI thread.</summary>
    public IReadOnlyList<PatchOffer> GetOffers(string? gameId = null)
    {
        var library = Library.List();
        var installed = Store.ListAll();
        var remote = _remote;
        static string Key(string g, string p) => (g + "/" + p).ToLowerInvariant();

        var keys = new Dictionary<string, (string game, string id)>();
        foreach (var e in library) keys[Key(e.Manifest.GameId, e.Manifest.Id)] = (e.Manifest.GameId, e.Manifest.Id);
        foreach (var r in remote) keys[Key(r.Entry.GameId, r.Entry.Id)] = (r.Entry.GameId, r.Entry.Id);
        foreach (var i in installed) keys[Key(i.GameId, i.PatchId)] = (i.GameId, i.PatchId);

        var res = new List<PatchOffer>();
        foreach (var (game, id) in keys.Values)
        {
            if (gameId is not null && !string.Equals(game, gameId, StringComparison.OrdinalIgnoreCase)) continue;
            var local = library.Where(e => Key(e.Manifest.GameId, e.Manifest.Id) == Key(game, id))
                .OrderByDescending(e => e.Manifest.Version, Comparer<string>.Create(VersionUtil.Compare)).FirstOrDefault();
            var rem = remote.FirstOrDefault(r => Key(r.Entry.GameId, r.Entry.Id) == Key(game, id));
            if (rem is not null && local is not null && VersionUtil.Compare(rem.Entry.Version, local.Manifest.Version) <= 0) rem = null;
            var inst = installed.FirstOrDefault(i => Key(i.GameId, i.PatchId) == Key(game, id));

            string version, name; string? desc = null, author = null; DateOnly? date = null; long size = 0;
            if (rem is not null) { version = rem.Entry.Version; name = rem.Entry.Name; desc = rem.Entry.Description; date = rem.Entry.ReleaseDate; size = rem.Entry.Size; }
            else if (local is not null) { var m = local.Manifest; version = m.Version; name = m.Name; desc = m.Description; author = m.Author; date = m.ReleaseDate; size = local.SizeBytes; }
            else { version = inst!.PatchVersion; name = inst.PatchName; }
            if (local is not null && author is null) author = local.Manifest.Author;

            var state = inst is null ? PatchState.NotInstalled
                : VersionUtil.Compare(version, inst.PatchVersion) > 0 ? PatchState.UpdateAvailable : PatchState.Installed;
            res.Add(new PatchOffer(game, id, name, version, desc, author, date, size, local, rem, inst, state));
        }
        return res.OrderBy(o => o.GameId).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<RemotePatch>> RefreshRemoteAsync(CancellationToken ct = default)
    {
        var repo = Settings.Current.PatchRepository;
        if (string.IsNullOrWhiteSpace(repo))
            throw new SonicException(ErrorCode.NotConfigured, "مخزن GitHub فارسی‌سازها در تنظیمات مشخص نشده است.");
        _remote = await _repo.ListAsync(repo, Settings.Current.IncludePrereleases, ct);
        Log.Info($"{_remote.Count} فارسی‌ساز از GitHub فهرست شد.");
        return _remote;
    }

    public Task<LibraryEntry> EnsureLocalAsync(PatchOffer o, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        o.Remote is { } r ? _repo.DownloadToLibraryAsync(r, Library, Paths, progress, ct)
        : Task.FromResult(o.Local ?? throw new SonicException(ErrorCode.MissingFile, "فایل بسته این فارسی‌ساز در دسترس نیست."));

    public async Task<PreflightReport> PreflightAsync(LibraryEntry entry, CancellationToken ct = default)
    {
        var game = RequireGame(entry.Manifest.GameId);
        using var pkg = PatchPackage.Open(entry.PackagePath);
        return await _installer.PreflightAsync(pkg, game, Registry.Get(game.Id), ct);
    }

    public async Task<InstallRecord> InstallAsync(LibraryEntry entry, InstallOptions? options,
        IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var game = RequireGame(entry.Manifest.GameId);
        var path = Registry.Get(game.Id) ?? throw new SonicException(ErrorCode.InvalidGameFolder, "ابتدا مسیر نصب بازی را مشخص کنید.");
        using var pkg = PatchPackage.Open(entry.PackagePath);
        var opt = options ?? new InstallOptions();
        opt.Source ??= entry.Source;
        return await _installer.InstallAsync(pkg, game, path, opt, progress, ct);
    }

    public Task<UninstallPlan> PlanUninstallAsync(InstallRecord rec, bool restoreModified, CancellationToken ct = default) =>
        _uninstaller.PlanAsync(rec, restoreModified, ct);

    public Task<UninstallResult> UninstallAsync(InstallRecord rec, UninstallOptions options,
        IProgress<OperationProgress>? progress, CancellationToken ct) =>
        _uninstaller.UninstallAsync(rec, Catalog.Find(rec.GameId), options, progress, ct);

    public void ForgetInstall(InstallRecord rec) => _uninstaller.ForgetInstall(rec, confirmed: true);

    /// <summary>True if the package would put executable/library files (exe, dll, ...) into the game folder.</summary>
    public bool HasExecutableContent(LibraryEntry entry)
    {
        using var pkg = PatchPackage.Open(entry.PackagePath);
        return pkg.ContainsExecutableContent;
    }

    // ---------- app updates ----------

    public Task<AppUpdateInfo> CheckAppUpdateAsync(CancellationToken ct = default)
    {
        var repo = Settings.Current.AppRepository;
        if (string.IsNullOrWhiteSpace(repo))
            throw new SonicException(ErrorCode.NotConfigured, "مخزن GitHub انتشار برنامه در تنظیمات مشخص نشده است.");
        return _updates.CheckAsync(repo, AppVersion, Settings.Current.IncludePrereleases, ct);
    }

    public Task<string> DownloadAppUpdateAsync(AppUpdateInfo info, bool portable, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        _updates.DownloadAsync(info, portable, Paths.DownloadsDir, progress, ct);
}
