using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

/// <summary>One patch row (used on the game page and the "available patches" page).</summary>
public sealed class PatchItemViewModel : ObservableObject
{
    public PatchOffer Offer { get; }
    public string GameName { get; }
    public string Name => Offer.Name;
    public string Version => Offer.LatestVersion;
    public string? Description => Offer.Description;
    public string? Author => Offer.Author;
    public string SizeText => Offer.SizeBytes > 0 ? Fmt.Size(Offer.SizeBytes) : "";
    public string DateText => Offer.ReleaseDate?.ToString("yyyy/MM/dd") ?? "";
    public string SourceText => Offer.Remote is not null ? "GitHub (نیاز به دریافت)" : Offer.Local is not null ? "کتابخانه محلی" : "فقط ثبت نصب";
    public string StateKey => Offer.State switch { PatchState.Installed => "installed", PatchState.UpdateAvailable => "update", _ => "none" };
    public string StatusText => Offer.State switch
    {
        PatchState.Installed => $"نصب‌شده (نسخه {Offer.Installed!.PatchVersion})",
        PatchState.UpdateAvailable => $"به‌روزرسانی موجود (نصب‌شده: {Offer.Installed!.PatchVersion})",
        _ => Offer.IsAvailable ? "نصب نشده" : "فایل بسته موجود نیست",
    };
    public bool CanDownload => Offer.Remote is not null;
    public bool CanInstall => Offer.State == PatchState.NotInstalled && Offer.Local is not null && Offer.Remote is null;
    public bool CanUpdate => Offer.State == PatchState.UpdateAvailable && Offer.Local is not null && Offer.Remote is null;
    public bool CanUninstall => Offer.Installed is not null;
    public bool CanRemoveFromLibrary => Offer.Local is not null && Offer.Installed is null;

    public AsyncRelayCommand DownloadCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public AsyncRelayCommand UpdateCommand { get; }
    public AsyncRelayCommand UninstallCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }

    public PatchItemViewModel(PatchOffer offer, string gameName, OperationHost host, PatchWorkflow wf, Func<Task> reload)
    {
        Offer = offer; GameName = gameName;
        DownloadCommand = new(async () => { await wf.DownloadToLibraryAsync(offer); await reload(); }, () => !host.IsBusy && CanDownload);
        InstallCommand = new(async () => { await wf.InstallAsync(offer); await reload(); }, () => !host.IsBusy && CanInstall);
        UpdateCommand = new(async () => { await wf.UpdateAsync(offer); await reload(); }, () => !host.IsBusy && CanUpdate);
        UninstallCommand = new(async () => { await wf.UninstallAsync(offer.Installed!); await reload(); }, () => !host.IsBusy && CanUninstall);
        RemoveCommand = new(async () => { await wf.RemoveFromLibraryAsync(offer); await reload(); }, () => !host.IsBusy && CanRemoveFromLibrary);
    }
}
