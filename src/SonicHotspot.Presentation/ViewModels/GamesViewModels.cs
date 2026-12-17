using System.Collections.ObjectModel;
using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

public sealed class GameCardViewModel : ObservableObject
{
    string _stateText = "", _stateKey = "none";
    string? _path, _version;
    int _installed, _available;

    public GameDefinition Game { get; }
    public string Name => Game.DisplayName;
    public string EnglishName => Game.Name;
    public string AccentColor => string.IsNullOrWhiteSpace(Game.AccentColor) ? "#2D8CFF" : Game.AccentColor!;
    public string Initials { get; }
    public string? Path { get => _path; private set => Set(ref _path, value); }
    public string? Version { get => _version; private set => Set(ref _version, value); }
    /// <summary>none | ready | invalid — used by the view for colors.</summary>
    public string StateKey { get => _stateKey; private set => Set(ref _stateKey, value); }
    public string StateText { get => _stateText; private set => Set(ref _stateText, value); }
    public int InstalledCount { get => _installed; private set { if (Set(ref _installed, value)) Raise(nameof(PatchSummary)); } }
    public int AvailableCount { get => _available; private set { if (Set(ref _available, value)) Raise(nameof(PatchSummary)); } }
    public string PatchSummary => $"{AvailableCount} فارسی‌ساز · {InstalledCount} نصب‌شده";
    public AsyncRelayCommand ManageCommand { get; }

    public GameCardViewModel(GameDefinition game, Func<GameCardViewModel, Task> open)
    {
        Game = game;
        Initials = string.Concat(game.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        ManageCommand = new AsyncRelayCommand(() => open(this));
    }

    public void Apply(GameState s, int available)
    {
        Path = s.Path;
        Version = s.Validation?.Version;
        InstalledCount = s.InstalledCount;
        AvailableCount = available;
        (StateKey, StateText) = s switch
        {
            { Path: null } => ("none", "مسیر بازی مشخص نشده"),
            { IsReady: true } => ("ready", "آماده"),
            _ => ("invalid", "مسیر نامعتبر"),
        };
    }
}

public sealed class GamesViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly PatchWorkflow _wf;
    readonly IDialogService _dialogs;
    readonly IShellService _shell;
    readonly List<GameCardViewModel> _all = new();
    string _search = "";
    GameDetailViewModel? _detail;

    public ObservableCollection<GameCardViewModel> Visible { get; } = new();
    public AsyncRelayCommand DetectCommand { get; }
    public RelayCommand BackCommand { get; }

    public string Search { get => _search; set { if (Set(ref _search, value)) ApplyFilter(); } }
    public GameDetailViewModel? Detail { get => _detail; private set { if (Set(ref _detail, value)) { Raise(nameof(IsDetailOpen)); Raise(nameof(IsListOpen)); } } }
    public bool IsDetailOpen => Detail is not null;
    public bool IsListOpen => Detail is null;
    public bool IsEmptyResult => Visible.Count == 0;

    public GamesViewModel(ManagerService svc, OperationHost host, PatchWorkflow wf, IDialogService dialogs, IShellService shell)
        : base("games", "بازی‌ها", "\uE7FC")
    {
        _svc = svc; _host = host; _wf = wf; _dialogs = dialogs; _shell = shell;
        DetectCommand = new(DetectAsync, () => !host.IsBusy);
        BackCommand = new(() => Detail = null);
        foreach (var g in svc.Catalog.Games) _all.Add(new GameCardViewModel(g, Open));
        ApplyFilter();
    }

    public override Task OnShownAsync() => ReloadAsync();

    Task Open(GameCardViewModel card)
    {
        Detail = new GameDetailViewModel(card.Game, _svc, _host, _wf, _dialogs, _shell, ReloadAsync);
        return Detail.ReloadAsync();
    }

    public Task OpenGameAsync(string gameId)
    {
        var card = _all.FirstOrDefault(c => c.Game.Id == gameId);
        return card is null ? Task.CompletedTask : Open(card);
    }

    void ApplyFilter()
    {
        var q = Search.Trim();
        var list = _all.Where(c => q.Length == 0
            || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || c.EnglishName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Visible.Clear();
        foreach (var c in list) Visible.Add(c);
        Raise(nameof(IsEmptyResult));
    }

    public async Task ReloadAsync()
    {
        var (states, offers) = await Task.Run(() => (_svc.GetGameStates(), _svc.GetOffers()));
        foreach (var c in _all)
        {
            var st = states.First(s => s.Game.Id == c.Game.Id);
            c.Apply(st, offers.Count(o => o.GameId == c.Game.Id && o.IsAvailable));
        }
        if (Detail is not null) await Detail.ReloadAsync();
    }

    public async Task DetectAsync()
    {
        IReadOnlyList<DetectedGame> found = Array.Empty<DetectedGame>();
        if (!await _host.RunAsync("جست‌وجوی بازی‌ها در Steam و Epic", async (p, ct) => found = await Task.Run(() => _svc.DetectGames(), ct), cancellable: false)) return;
        var s = _svc.ApplyDetected(found);
        if (s.Found == 0)
            _dialogs.ShowMessage("بازی‌ای پیدا نشد", "هیچ بازی Sonic در Steam یا Epic Games پیدا نشد. اگر بازی را جای دیگری نصب کرده‌اید، در صفحه هر بازی مسیر را دستی انتخاب کنید.", MessageKind.Info);
        else
            _dialogs.ShowMessage("جست‌وجو تمام شد",
                $"{s.Found} بازی پیدا شد: {s.NewlyConfigured} مسیر جدید ثبت شد و {s.AlreadyConfigured} بازی از قبل تنظیم بود.", MessageKind.Success,
                found.Select(f => $"{f.Game.DisplayName} ← {f.Folder} ({f.Store})").ToList());
        await ReloadAsync();
    }
}

public sealed class GameDetailViewModel : ObservableObject
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly PatchWorkflow _wf;
    readonly IDialogService _dialogs;
    readonly IShellService _shell;
    readonly Func<Task> _parentReload;
    string? _path, _version;
    string _stateText = "", _stateKey = "none";

    public GameDefinition Game { get; }
    public string Name => Game.DisplayName;
    public string EnglishName => Game.Name;
    public string AccentColor => string.IsNullOrWhiteSpace(Game.AccentColor) ? "#2D8CFF" : Game.AccentColor!;
    public string? Path { get => _path; private set { if (Set(ref _path, value)) Raise(nameof(PathText)); } }
    public string PathText => Path ?? "مسیر بازی هنوز مشخص نشده است.";
    public string? Version { get => _version; private set { if (Set(ref _version, value)) Raise(nameof(VersionText)); } }
    public string VersionText => Version is null ? "نسخه بازی: نامشخص" : $"نسخه بازی: {Version}";
    public string StateKey { get => _stateKey; private set => Set(ref _stateKey, value); }
    public string StateText { get => _stateText; private set => Set(ref _stateText, value); }
    public bool HasPath => Path is not null;
    public bool HasPatches => Patches.Count > 0;
    public bool NoPatches => Patches.Count == 0;
    public ObservableCollection<PatchItemViewModel> Patches { get; } = new();

    public AsyncRelayCommand BrowseCommand { get; }
    public AsyncRelayCommand AutoDetectCommand { get; }
    public AsyncRelayCommand ForgetPathCommand { get; }
    public AsyncRelayCommand ImportCommand { get; }
    public AsyncRelayCommand RefreshOnlineCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public GameDetailViewModel(GameDefinition game, ManagerService svc, OperationHost host, PatchWorkflow wf,
        IDialogService dialogs, IShellService shell, Func<Task> parentReload)
    {
        Game = game; _svc = svc; _host = host; _wf = wf; _dialogs = dialogs; _shell = shell; _parentReload = parentReload;
        BrowseCommand = new(BrowseAsync, () => !host.IsBusy);
        AutoDetectCommand = new(AutoDetectAsync, () => !host.IsBusy);
        ForgetPathCommand = new(ForgetAsync, () => !host.IsBusy && HasPath);
        ImportCommand = new(ImportAsync, () => !host.IsBusy);
        RefreshOnlineCommand = new(RefreshOnlineAsync, () => !host.IsBusy);
        OpenFolderCommand = new(() => { if (Path is not null) _shell.OpenFolder(Path); }, () => HasPath);
    }

    public async Task ReloadAsync()
    {
        var (state, offers) = await Task.Run(() => (_svc.GetGameState(Game), _svc.GetOffers(Game.Id)));
        Path = state.Path;
        Version = state.Validation?.Version;
        (StateKey, StateText) = state switch
        {
            { Path: null } => ("none", "مسیر بازی مشخص نشده"),
            { IsReady: true } => ("ready", "آماده"),
            _ => ("invalid", state.Validation?.Error ?? "مسیر نامعتبر"),
        };
        Raise(nameof(HasPath));
        Patches.Clear();
        foreach (var o in offers) Patches.Add(new PatchItemViewModel(o, Name, _host, _wf, _parentReload));
        Raise(nameof(HasPatches)); Raise(nameof(NoPatches));
        CommandBase.RaiseAll();
    }

    async Task BrowseAsync()
    {
        var folder = _dialogs.PickFolder($"پوشه نصب «{Name}» را انتخاب کنید");
        if (folder is null) return;
        var v = _svc.SetGamePath(Game.Id, folder);
        if (!v.IsValid) _dialogs.ShowMessage("پوشه معتبر نیست", v.Error ?? "پوشه انتخاب‌شده معتبر نیست.", MessageKind.Warning);
        else _host.Notify($"مسیر «{Name}» ذخیره شد.");
        await _parentReload();
    }

    async Task AutoDetectAsync()
    {
        IReadOnlyList<DetectedGame> found = Array.Empty<DetectedGame>();
        if (!await _host.RunAsync("جست‌وجوی بازی", async (p, ct) => found = await Task.Run(() => _svc.DetectGames(Game.Id), ct), cancellable: false)) return;
        if (found.Count == 0)
        {
            _dialogs.ShowMessage("پیدا نشد", $"«{Name}» در Steam یا Epic پیدا نشد. مسیر را دستی انتخاب کنید.", MessageKind.Info);
            return;
        }
        var v = _svc.SetGamePath(Game.Id, found[0].Folder);
        if (v.IsValid) _host.Notify($"«{Name}» در {found[0].Store} پیدا شد.");
        await _parentReload();
    }

    async Task ForgetAsync()
    {
        if (!_dialogs.Confirm("فراموش‌کردن مسیر", $"مسیر ذخیره‌شده «{Name}» پاک شود؟ (به فایل‌های بازی دست نمی‌زند)", "پاک شود")) return;
        try { _svc.ForgetGamePath(Game.Id); }
        catch (SonicException ex) { _dialogs.ShowMessage("ممکن نیست", ex.Message, MessageKind.Warning); }
        await _parentReload();
    }

    async Task ImportAsync()
    {
        var file = _dialogs.PickFile("انتخاب بسته فارسی‌ساز", "بسته فارسی‌ساز (*.zip)|*.zip");
        if (file is null) return;
        LibraryEntry? entry = null;
        if (!await _host.RunAsync("بررسی و افزودن بسته", (p, ct) => { entry = _svc.ImportPackage(file); return Task.CompletedTask; }, cancellable: false)) return;
        if (!string.Equals(entry!.Manifest.GameId, Game.Id, StringComparison.OrdinalIgnoreCase))
            _dialogs.ShowMessage("بسته برای بازی دیگری است",
                $"این بسته به کتابخانه افزوده شد، اما برای «{entry.Manifest.GameId}» ساخته شده و در صفحه این بازی نمایش داده نمی‌شود.", MessageKind.Warning);
        else _host.Notify($"بسته «{entry.Manifest.Name}» افزوده شد.");
        await _parentReload();
    }

    async Task RefreshOnlineAsync()
    {
        if (!await _host.RunAsync("دریافت فهرست فارسی‌سازها از GitHub", (p, ct) => _svc.RefreshRemoteAsync(ct))) return;
        await _parentReload();
    }
}
