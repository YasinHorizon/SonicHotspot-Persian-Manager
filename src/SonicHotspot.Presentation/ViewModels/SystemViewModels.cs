using System.Collections.ObjectModel;
using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

public sealed class SettingsViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly IShellService _shell;
    string _patchRepo = "", _appRepo = "", _error = "";
    bool _prerelease, _checkOnStart, _dark;

    public event Action<string>? ThemeChanged;

    public string PatchRepository { get => _patchRepo; set => Set(ref _patchRepo, value); }
    public string AppRepository { get => _appRepo; set => Set(ref _appRepo, value); }
    public bool IncludePrereleases { get => _prerelease; set => Set(ref _prerelease, value); }
    public bool CheckUpdatesOnStart { get => _checkOnStart; set => Set(ref _checkOnStart, value); }
    public bool IsDarkTheme { get => _dark; set => Set(ref _dark, value); }
    public string ErrorText { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => ErrorText.Length > 0;
    public string DataFolder => _svc.Paths.Root;
    public string DataModeText => _svc.Paths.IsPortable
        ? "حالت قابل حمل: همه داده‌ها (تنظیمات، پشتیبان‌ها، گزارش‌ها) کنار برنامه در پوشه Data ذخیره می‌شوند. هنگام جابه‌جایی، پوشه Data را هم ببرید."
        : "داده‌ها (تنظیمات، پشتیبان‌ها، گزارش‌ها) در پوشه کاربر ویندوز ذخیره می‌شوند و با حذف برنامه پاک نمی‌شوند.";
    public string UserGamesFolder => _svc.Paths.UserGamesDir;

    public RelayCommand SaveCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand OpenGamesFolderCommand { get; }

    public SettingsViewModel(ManagerService svc, OperationHost host, IShellService shell) : base("settings", "تنظیمات", "\uE713")
    {
        _svc = svc; _host = host; _shell = shell;
        SaveCommand = new(Save);
        OpenDataFolderCommand = new(() => _shell.OpenFolder(_svc.Paths.Root));
        OpenGamesFolderCommand = new(() => _shell.OpenFolder(_svc.Paths.UserGamesDir));
        Load();
    }

    public override Task OnShownAsync() { Load(); return Task.CompletedTask; }

    void Load()
    {
        var s = _svc.Settings.Current;
        PatchRepository = s.PatchRepository ?? "";
        AppRepository = s.AppRepository ?? "";
        IncludePrereleases = s.IncludePrereleases;
        CheckUpdatesOnStart = s.CheckUpdatesOnStart;
        IsDarkTheme = s.Theme != "light";
        ErrorText = "";
    }

    void Save()
    {
        var p = PatchRepository.Trim();
        var a = AppRepository.Trim();
        if (p.Length > 0 && !SettingsStore.IsValidRepo(p)) { ErrorText = "نشانی مخزن فارسی‌سازها باید به شکل «نام‌کاربری/نام‌مخزن» باشد."; return; }
        if (a.Length > 0 && !SettingsStore.IsValidRepo(a)) { ErrorText = "نشانی مخزن انتشار برنامه باید به شکل «نام‌کاربری/نام‌مخزن» باشد."; return; }
        ErrorText = "";
        var s = _svc.Settings.Current;
        s.PatchRepository = p.Length == 0 ? null : p;
        s.AppRepository = a.Length == 0 ? null : a;
        s.IncludePrereleases = IncludePrereleases;
        s.CheckUpdatesOnStart = CheckUpdatesOnStart;
        var theme = IsDarkTheme ? "dark" : "light";
        var themeChanged = s.Theme != theme;
        s.Theme = theme;
        _svc.Settings.Save();
        _host.Notify("تنظیمات ذخیره شد.");
        if (themeChanged) ThemeChanged?.Invoke(theme);
    }
}

public sealed class UpdatesViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly OperationHost _host;
    readonly IDialogService _dialogs;
    readonly IShellService _shell;
    AppUpdateInfo? _info;
    string _status = "بررسی نشده است.";
    string? _downloaded;

    public string CurrentVersion => _svc.AppVersion;
    public AppUpdateInfo? Info { get => _info; private set { if (Set(ref _info, value)) { Raise(nameof(HasUpdate)); Raise(nameof(LatestVersion)); Raise(nameof(Notes)); Raise(nameof(CanDownloadInstaller)); Raise(nameof(CanDownloadPortable)); } } }
    public bool HasUpdate => Info is { IsNewer: true };
    public string LatestVersion => Info?.LatestVersion ?? "";
    public string Notes => string.IsNullOrWhiteSpace(Info?.Notes) ? "توضیحی منتشر نشده است." : Info!.Notes;
    public string StatusText { get => _status; private set => Set(ref _status, value); }
    public string? DownloadedPath { get => _downloaded; private set { if (Set(ref _downloaded, value)) Raise(nameof(HasDownloaded)); } }
    public bool HasDownloaded => DownloadedPath is not null;
    public bool CanDownloadInstaller => HasUpdate && Info!.InstallerAsset is not null && Info.InstallerSha256 is not null;
    public bool CanDownloadPortable => HasUpdate && Info!.PortableAsset is not null && Info.PortableSha256 is not null;

    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand DownloadInstallerCommand { get; }
    public AsyncRelayCommand DownloadPortableCommand { get; }
    public RelayCommand RevealCommand { get; }

    public UpdatesViewModel(ManagerService svc, OperationHost host, IDialogService dialogs, IShellService shell)
        : base("updates", "به‌روزرسانی‌ها", "\uE895")
    {
        _svc = svc; _host = host; _dialogs = dialogs; _shell = shell;
        CheckCommand = new(() => CheckAsync(silent: false), () => !host.IsBusy);
        DownloadInstallerCommand = new(() => DownloadAsync(false), () => !host.IsBusy && CanDownloadInstaller);
        DownloadPortableCommand = new(() => DownloadAsync(true), () => !host.IsBusy && CanDownloadPortable);
        RevealCommand = new(() => { if (DownloadedPath is not null) _shell.RevealFile(DownloadedPath); }, () => HasDownloaded);
    }

    /// <summary>silent = startup check: failures only go to the log/status line, never to a dialog.</summary>
    public async Task CheckAsync(bool silent)
    {
        if (silent)
        {
            try { Info = await _svc.CheckAppUpdateAsync(); StatusText = Describe(); }
            catch (SonicException ex) { StatusText = "بررسی نسخه جدید انجام نشد: " + ex.Message; _svc.Log.Warn(StatusText); }
            return;
        }
        AppUpdateInfo? info = null;
        if (!await _host.RunAsync("بررسی نسخه جدید", async (p, ct) => info = await _svc.CheckAppUpdateAsync(ct), cancellable: true))
        {
            StatusText = "بررسی انجام نشد (جزئیات در پیام خطا).";
            return;
        }
        Info = info;
        StatusText = Describe();
    }

    string Describe() => Info is null ? "بررسی نشده است."
        : Info.IsNewer ? $"نسخه جدید {Info.LatestVersion} منتشر شده است (نسخه فعلی شما: {CurrentVersion})."
        : $"شما از آخرین نسخه ({CurrentVersion}) استفاده می‌کنید.";

    async Task DownloadAsync(bool portable)
    {
        if (Info is null) return;
        if (!_dialogs.Confirm("دریافت نسخه جدید",
                $"نسخه {Info.LatestVersion} ({(portable ? "قابل حمل" : "نصب‌کننده")}) از GitHub دریافت شود؟\nپس از دریافت، صحت فایل با SHA-256 بررسی می‌شود. برنامه فایل را خودکار اجرا نمی‌کند؛ خودتان آن را اجرا می‌کنید.",
                "دریافت")) return;
        string? path = null;
        if (!await _host.RunAsync("دریافت نسخه جدید", async (p, ct) => path = await _svc.DownloadAppUpdateAsync(Info, portable, p, ct))) return;
        DownloadedPath = path;
        _host.Notify("فایل دریافت و صحت آن تأیید شد.");
        _dialogs.ShowMessage("دریافت کامل شد", "فایل با موفقیت دریافت شد و هش آن با مقدار منتشرشده یکی بود.", MessageKind.Success, new[] { path! });
    }
}

public sealed class LogEntryViewModel
{
    public LogEntry Entry { get; }
    public LogEntryViewModel(LogEntry e) { Entry = e; }
    public string Time => Entry.Time.ToString("HH:mm:ss");
    public string Date => Entry.Time.ToString("yyyy/MM/dd");
    public string SeverityKey => Entry.Severity switch { LogSeverity.Error => "error", LogSeverity.Warning => "warning", _ => "info" };
    public string SeverityText => Entry.Severity switch { LogSeverity.Error => "خطا", LogSeverity.Warning => "هشدار", _ => "اطلاع" };
    public string Message => Entry.Message;
    public string? Details => Entry.Details;
    public string AsText() => $"{Entry.Time:yyyy-MM-dd HH:mm:ss} [{SeverityText}] {Entry.Message}" + (Entry.Details is null ? "" : Environment.NewLine + Entry.Details);
}

public sealed class LogViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly IShellService _shell;
    readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    bool _onlyProblems = true;

    public ObservableCollection<LogEntryViewModel> Entries { get; } = new();
    public bool IsEmpty => Entries.Count == 0;
    public bool OnlyProblems { get => _onlyProblems; set { if (Set(ref _onlyProblems, value)) Reload(); } }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand CopyCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    public LogViewModel(ManagerService svc, IShellService shell) : base("log", "گزارش‌ها", "\uE7C3")
    {
        _svc = svc; _shell = shell;
        RefreshCommand = new(Reload);
        CopyCommand = new(() => _shell.CopyText(string.Join(Environment.NewLine + Environment.NewLine, Entries.Select(e => e.AsText()))), () => Entries.Count > 0);
        OpenFolderCommand = new(() => _shell.OpenFolder(_svc.Paths.LogsDir));
        svc.Log.Written += (_, e) =>
        {
            void Add()
            {
                if (OnlyProblems && e.Severity == LogSeverity.Info) return;
                Entries.Add(new LogEntryViewModel(e));
                Raise(nameof(IsEmpty));
            }
            if (_ui is not null) _ui.Post(_ => Add(), null); else Add();
        };
        Reload();
    }

    public override Task OnShownAsync() { Reload(); return Task.CompletedTask; }

    void Reload()
    {
        Entries.Clear();
        foreach (var e in _svc.Log.Recent(500, OnlyProblems).Reverse()) Entries.Add(new LogEntryViewModel(e));
        Raise(nameof(IsEmpty));
        CommandBase.RaiseAll();
    }
}

public sealed class AboutViewModel : PageViewModel
{
    const string Website = "https://sonichotspot.ir/";
    const string Repository = "https://github.com/YasinHorizon/SonicHotspot-Persian-Manager";

    public string ProductName => "Sonic Hotspot Persian Manager";
    public string Brand => "Sonic Hotspot";
    public string Version { get; }
    public string Description => "نصب، حذف، مدیریت و به‌روزرسانی فارسی‌ساز بازی‌های Sonic — با پشتیبان‌گیری خودکار و امکان بازگردانی نسخه اصلی.";
    public string Legal => "این برنامه هیچ بازی یا فایل دارای حق نشری را همراه خود ندارد و منتشر نمی‌کند. فقط فارسی‌سازهای مجاز نصب می‌شوند. Sonic و شخصیت‌های آن متعلق به SEGA هستند و این پروژه وابسته به SEGA نیست.";
    public RelayCommand OpenWebsiteCommand { get; }
    public RelayCommand OpenRepositoryCommand { get; }

    public AboutViewModel(string version, IShellService shell) : base("about", "درباره نرم‌افزار", "\uE946")
    {
        Version = version;
        OpenWebsiteCommand = new(() => shell.OpenUrl(Website));
        OpenRepositoryCommand = new(() => shell.OpenUrl(Repository));
    }
}
