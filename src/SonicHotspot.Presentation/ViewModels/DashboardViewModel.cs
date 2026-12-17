using System.Collections.ObjectModel;
using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

public sealed class DashboardViewModel : PageViewModel
{
    readonly ManagerService _svc;
    readonly INavigator _nav;
    readonly GamesViewModel _games;
    readonly UpdatesViewModel _updates;
    int _ready, _total, _installed;
    string _backupText = "", _note = "";

    public int GamesReady { get => _ready; private set => Set(ref _ready, value); }
    public int GamesTotal { get => _total; private set => Set(ref _total, value); }
    public int InstalledCount { get => _installed; private set => Set(ref _installed, value); }
    public string BackupText { get => _backupText; private set => Set(ref _backupText, value); }
    public string StartupNote { get => _note; set { if (Set(ref _note, value)) Raise(nameof(HasNote)); } }
    public bool HasNote => StartupNote.Length > 0;
    public bool HasUpdate => _updates.HasUpdate;
    public string UpdateText => _updates.HasUpdate ? $"نسخه جدید {_updates.LatestVersion} منتشر شده است." : "";
    public ObservableCollection<LogEntryViewModel> Recent { get; } = new();

    public AsyncRelayCommand DetectCommand { get; }
    public AsyncRelayCommand GoGamesCommand { get; }
    public AsyncRelayCommand GoUpdatesCommand { get; }
    public AsyncRelayCommand CheckUpdatesCommand { get; }

    public DashboardViewModel(ManagerService svc, OperationHost host, INavigator nav, GamesViewModel games, UpdatesViewModel updates)
        : base("dashboard", "داشبورد", "\uE80F")
    {
        _svc = svc; _nav = nav; _games = games; _updates = updates;
        DetectCommand = new(() => _games.DetectAsync(), () => !host.IsBusy);
        GoGamesCommand = new(() => _nav.NavigateAsync("games"));
        GoUpdatesCommand = new(() => _nav.NavigateAsync("updates"));
        CheckUpdatesCommand = new(async () => { await _nav.NavigateAsync("updates"); await _updates.CheckAsync(silent: false); }, () => !host.IsBusy);
        updates.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(UpdatesViewModel.HasUpdate)) { Raise(nameof(HasUpdate)); Raise(nameof(UpdateText)); } };
    }

    public override async Task OnShownAsync()
    {
        var (states, installed, backups) = await Task.Run(() => (_svc.GetGameStates(), _svc.Store.ListAll().Count, _svc.Backups.List()));
        GamesTotal = states.Count;
        GamesReady = states.Count(s => s.IsReady);
        InstalledCount = installed;
        BackupText = backups.Count == 0 ? "بدون پشتیبان" : $"{backups.Count} پشتیبان · {Fmt.Size(backups.Sum(b => b.SizeBytes))}";
        Recent.Clear();
        foreach (var e in _svc.Log.Recent(6).Reverse()) Recent.Add(new LogEntryViewModel(e));
        Raise(nameof(HasUpdate)); Raise(nameof(UpdateText));
    }
}
