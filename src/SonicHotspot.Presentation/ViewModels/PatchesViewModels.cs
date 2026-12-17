using System.Collections.ObjectModel;
using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

public sealed record GameFilterItem(string? GameId, string Name);

/// <summary>"فارسی‌سازهای موجود": everything in the library plus the last GitHub listing, for all games.</summary>
public sealed class AvailablePatchesViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly PatchWorkflow _wf;
    readonly IDialogService _dialogs;
    List<PatchOffer> _offers = new();
    string _search = "";
    GameFilterItem _filter;
    string _remoteStatus = "";

    public ObservableCollection<PatchItemViewModel> Items { get; } = new();
    public IReadOnlyList<GameFilterItem> Filters { get; }
    public AsyncRelayCommand RefreshOnlineCommand { get; }
    public AsyncRelayCommand ImportCommand { get; }

    public string Search { get => _search; set { if (Set(ref _search, value)) Rebuild(); } }
    public GameFilterItem SelectedFilter { get => _filter; set { if (Set(ref _filter, value)) Rebuild(); } }
    public bool IsEmpty => Items.Count == 0;
    public string RemoteStatus { get => _remoteStatus; private set => Set(ref _remoteStatus, value); }

    public AvailablePatchesViewModel(ManagerService svc, OperationHost host, PatchWorkflow wf, IDialogService dialogs)
        : base("available", "فارسی‌سازهای موجود", "\uE896")
    {
        _svc = svc; _host = host; _wf = wf; _dialogs = dialogs;
        Filters = new[] { new GameFilterItem(null, "همه بازی‌ها") }.Concat(svc.Catalog.Games.Select(g => new GameFilterItem(g.Id, g.DisplayName))).ToList();
        _filter = Filters[0];
        RefreshOnlineCommand = new(RefreshOnlineAsync, () => !host.IsBusy);
        ImportCommand = new(ImportAsync, () => !host.IsBusy);
    }

    public override Task OnShownAsync() => ReloadAsync();

    public async Task ReloadAsync()
    {
        _offers = (await Task.Run(() => _svc.GetOffers())).ToList();
        RemoteStatus = string.IsNullOrWhiteSpace(_svc.Settings.Current.PatchRepository)
            ? "مخزن GitHub فارسی‌سازها در تنظیمات مشخص نشده است؛ فقط بسته‌های محلی نمایش داده می‌شوند."
            : $"مخزن: {_svc.Settings.Current.PatchRepository} · {_svc.RemoteCache.Count} مورد از آخرین دریافت";
        Rebuild();
    }

    void Rebuild()
    {
        var q = Search.Trim();
        var list = _offers.Where(o => (SelectedFilter.GameId is null || o.GameId == SelectedFilter.GameId)
            && (q.Length == 0 || o.Name.Contains(q, StringComparison.OrdinalIgnoreCase)));
        Items.Clear();
        foreach (var o in list)
            Items.Add(new PatchItemViewModel(o, _svc.Catalog.Find(o.GameId)?.DisplayName ?? o.GameId, _host, _wf, ReloadAsync));
        Raise(nameof(IsEmpty));
        CommandBase.RaiseAll();
    }

    async Task RefreshOnlineAsync()
    {
        if (!await _host.RunAsync("دریافت فهرست فارسی‌سازها از GitHub", (p, ct) => _svc.RefreshRemoteAsync(ct))) return;
        _host.Notify($"{_svc.RemoteCache.Count} فارسی‌ساز در GitHub پیدا شد.");
        await ReloadAsync();
    }

    async Task ImportAsync()
    {
        var file = _dialogs.PickFile("انتخاب بسته فارسی‌ساز", "بسته فارسی‌ساز (*.zip)|*.zip");
        if (file is null) return;
        LibraryEntry? entry = null;
        if (!await _host.RunAsync("بررسی و افزودن بسته", (p, ct) => { entry = _svc.ImportPackage(file); return Task.CompletedTask; }, cancellable: false)) return;
        _host.Notify($"بسته «{entry!.Manifest.Name}» افزوده شد.");
        await ReloadAsync();
    }
}

public sealed class InstalledItemViewModel
{
    public InstallRecord Record { get; }
    public string GameName { get; }
    public string PatchName => Record.PatchName;
    public string Version => Record.PatchVersion;
    public string DateText => Fmt.Date(Record.InstalledAt);
    public string FilesText => $"{Record.Files.Count} فایل";
    public string PathText => Record.GamePath;
    public AsyncRelayCommand UninstallCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public InstalledItemViewModel(InstallRecord rec, string gameName, OperationHost host, PatchWorkflow wf, IShellService shell, Func<Task> reload)
    {
        Record = rec; GameName = gameName;
        UninstallCommand = new(async () => { await wf.UninstallAsync(rec); await reload(); }, () => !host.IsBusy);
        OpenFolderCommand = new(() => shell.OpenFolder(rec.GamePath));
    }
}

public sealed class InstalledViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly PatchWorkflow _wf;
    readonly IShellService _shell;

    public ObservableCollection<InstalledItemViewModel> Items { get; } = new();
    public bool IsEmpty => Items.Count == 0;

    public InstalledViewModel(ManagerService svc, OperationHost host, PatchWorkflow wf, IShellService shell)
        : base("installed", "فارسی‌سازهای نصب‌شده", "\uE73E")
    {
        _svc = svc; _host = host; _wf = wf; _shell = shell;
    }

    public override Task OnShownAsync() => ReloadAsync();

    public async Task ReloadAsync()
    {
        var records = await Task.Run(() => _svc.Store.ListAll());
        Items.Clear();
        foreach (var r in records.OrderByDescending(x => x.InstalledAt))
            Items.Add(new InstalledItemViewModel(r, _svc.Catalog.Find(r.GameId)?.DisplayName ?? r.GameId, _host, _wf, _shell, ReloadAsync));
        Raise(nameof(IsEmpty));
    }
}

public sealed class BackupItemViewModel : ObservableObject
{
    string _health = "بررسی نشده";
    string _healthKey = "none";
    public BackupInfo Info { get; }
    public string GameName { get; }
    public string PatchName => Info.Record.PatchName;
    public string DateText => Fmt.Date(Info.Record.InstalledAt);
    public string SizeText => Fmt.Size(Info.SizeBytes);
    public int FileCount => Info.FileCount;
    public string Health { get => _health; private set => Set(ref _health, value); }
    /// <summary>none | ok | bad</summary>
    public string HealthKey { get => _healthKey; private set => Set(ref _healthKey, value); }
    public AsyncRelayCommand VerifyCommand { get; }
    public AsyncRelayCommand RestoreCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public BackupItemViewModel(BackupInfo info, string gameName, ManagerService svc, OperationHost host, PatchWorkflow wf,
        IDialogService dialogs, IShellService shell, Func<Task> reload)
    {
        Info = info; GameName = gameName;
        VerifyCommand = new(async () =>
        {
            List<string> problems = new();
            if (!await host.RunAsync("بررسی سلامت نسخه پشتیبان", async (p, ct) => problems = await svc.Backups.VerifyAsync(info.Record, ct))) return;
            if (problems.Count == 0) { Health = "سالم"; HealthKey = "ok"; }
            else { Health = "مشکل دارد"; HealthKey = "bad"; dialogs.ShowMessage("نسخه پشتیبان مشکل دارد", "این پشتیبان کامل و سالم نیست؛ بازگردانی از آن ممکن نیست.", MessageKind.Error, problems); }
        }, () => !host.IsBusy);
        RestoreCommand = new(async () => { await wf.UninstallAsync(info.Record); await reload(); }, () => !host.IsBusy);
        OpenFolderCommand = new(() => shell.OpenFolder(info.Path));
    }
}

public sealed class BackupsViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly PatchWorkflow _wf;
    readonly IDialogService _dialogs;
    readonly IShellService _shell;
    string _total = "";

    public ObservableCollection<BackupItemViewModel> Items { get; } = new();
    public bool IsEmpty => Items.Count == 0;
    public string TotalText { get => _total; private set => Set(ref _total, value); }

    public BackupsViewModel(ManagerService svc, OperationHost host, PatchWorkflow wf, IDialogService dialogs, IShellService shell)
        : base("backups", "نسخه‌های پشتیبان", "\uE777")
    {
        _svc = svc; _host = host; _wf = wf; _dialogs = dialogs; _shell = shell;
    }

    public override Task OnShownAsync() => ReloadAsync();

    public async Task ReloadAsync()
    {
        var infos = await Task.Run(() => _svc.Backups.List());
        Items.Clear();
        foreach (var i in infos.OrderByDescending(x => x.Record.InstalledAt))
            Items.Add(new BackupItemViewModel(i, _svc.Catalog.Find(i.Record.GameId)?.DisplayName ?? i.Record.GameId, _svc, _host, _wf, _dialogs, _shell, ReloadAsync));
        TotalText = infos.Count == 0 ? "" : $"{infos.Count} پشتیبان · مجموع {Fmt.Size(infos.Sum(x => x.SizeBytes))}";
        Raise(nameof(IsEmpty));
    }
}
