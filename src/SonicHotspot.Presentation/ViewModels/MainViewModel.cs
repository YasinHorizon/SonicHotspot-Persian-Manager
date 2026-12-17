using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

/// <summary>Root view-model: owns every page, navigation, the busy overlay and the startup sequence.</summary>
public sealed class MainViewModel : ObservableObject, INavigator
{
    readonly ManagerService _svc;
    readonly IDialogService _dialogs;
    PageViewModel _current;
    bool _compact;

    public OperationHost Host { get; }
    public IReadOnlyList<PageViewModel> Pages { get; }
    public DashboardViewModel Dashboard { get; }
    public GamesViewModel Games { get; }
    public AvailablePatchesViewModel Available { get; }
    public InstalledViewModel Installed { get; }
    public BackupsViewModel Backups { get; }
    public SettingsViewModel Settings { get; }
    public UpdatesViewModel Updates { get; }
    public LogViewModel Log { get; }
    public AboutViewModel About { get; }
    public AsyncRelayCommand<PageViewModel> NavigateCommand { get; }

    public string WindowTitle => $"Sonic Hotspot Persian Manager  {_svc.AppVersion}";
    public string Version => _svc.AppVersion;
    public PageViewModel Current { get => _current; private set => Set(ref _current, value); }
    /// <summary>Set by the window when it becomes narrow: the navigation shows icons only.</summary>
    public bool IsCompactNav { get => _compact; set => Set(ref _compact, value); }

    public MainViewModel(ManagerService svc, IDialogService dialogs, IShellService shell)
    {
        _svc = svc; _dialogs = dialogs;
        Host = new OperationHost(dialogs, svc.Log);
        var wf = new PatchWorkflow(svc, dialogs, Host);
        Games = new GamesViewModel(svc, Host, wf, dialogs, shell);
        Available = new AvailablePatchesViewModel(svc, Host, wf, dialogs);
        Installed = new InstalledViewModel(svc, Host, wf, shell);
        Backups = new BackupsViewModel(svc, Host, wf, dialogs, shell);
        Settings = new SettingsViewModel(svc, Host, shell);
        Updates = new UpdatesViewModel(svc, Host, dialogs, shell);
        Log = new LogViewModel(svc, shell);
        About = new AboutViewModel(svc.AppVersion, shell);
        Dashboard = new DashboardViewModel(svc, Host, this, Games, Updates);
        Pages = new PageViewModel[] { Dashboard, Games, Available, Installed, Backups, Settings, Updates, Log, About };
        _current = Dashboard;
        NavigateCommand = new(p => p is null ? Task.CompletedTask : NavigateAsync(p.Key));
    }

    public async Task NavigateAsync(string pageKey)
    {
        var page = Pages.FirstOrDefault(p => p.Key == pageKey);
        if (page is null) return;
        Current = page;
        await page.OnShownAsync();
    }

    /// <summary>Startup: repair interrupted installs first, then show the dashboard and (optionally) check for updates quietly.</summary>
    public async Task InitializeAsync()
    {
        try
        {
            var report = await _svc.Recovery.RecoverAsync();
            if (report.RolledBack > 0)
            {
                var note = $"اجرای قبلی برنامه وسط نصب بسته شده بود. {report.RolledBack} نصب نیمه‌کاره بازگردانده شد و فایل‌های بازی به حالت قبل برگشتند.";
                Dashboard.StartupNote = note;
                _dialogs.ShowMessage("بازیابی پس از بسته‌شدن ناگهانی", note, MessageKind.Warning);
            }
            if (report.Problems.Count > 0)
                _dialogs.ShowMessage("بازیابی کامل نشد", "برخی موارد نیمه‌کاره بازگردانده نشدند. جزئیات در صفحه «گزارش‌ها» هم ثبت شده است.", MessageKind.Error, report.Problems);
        }
        catch (Exception ex) when (ex is SonicException or IOException or UnauthorizedAccessException)
        {
            _svc.Log.Error("بازیابی هنگام شروع ناموفق بود", ex);
            _dialogs.ShowMessage("خطا در بازیابی", ex.Message, MessageKind.Error);
        }

        await NavigateAsync("dashboard");
        if (_svc.Settings.Current.CheckUpdatesOnStart && !string.IsNullOrWhiteSpace(_svc.Settings.Current.AppRepository))
            await Updates.CheckAsync(silent: true);
    }
}
