using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

/// <summary>
/// User-facing flows (install / update / uninstall / remove from library): checks, honest confirmations, then the Core call.
/// Nothing changes game files unless the user explicitly confirmed it here.
/// </summary>
public sealed class PatchWorkflow
{
    readonly ManagerService _svc;
    readonly IDialogService _dialogs;
    readonly OperationHost _host;

    public PatchWorkflow(ManagerService svc, IDialogService dialogs, OperationHost host)
    {
        _svc = svc; _dialogs = dialogs; _host = host;
    }

    /// <summary>Downloads a remote package into the local library without touching game files.</summary>
    public async Task DownloadToLibraryAsync(PatchOffer offer)
    {
        if (offer.Remote is null) return;
        var entry = await EnsureLocalAsync(offer);
        if (entry is null) return;

        _host.Notify($"بسته «{entry.Manifest.Name}» نسخه {entry.Manifest.Version} دریافت و به کتابخانه افزوده شد.");
        _dialogs.ShowMessage("دریافت انجام شد",
            $"«{entry.Manifest.Name}» از GitHub دریافت و صحت SHA-256 آن بررسی شد. برای نصب، مسیر بازی را مشخص کنید و سپس دکمه نصب را بزنید.",
            MessageKind.Success);
    }

    public async Task InstallAsync(PatchOffer offer)
    {
        var game = _svc.RequireGame(offer.GameId);
        if (!RequireGamePath(game)) return;
        var entry = await EnsureLocalAsync(offer);
        if (entry is null) return;
        await InstallCoreAsync(offer, entry, game, confirmStart: true);
    }

    public async Task UpdateAsync(PatchOffer offer)
    {
        if (offer.Installed is not { } old) return;
        var game = _svc.RequireGame(offer.GameId);
        if (!RequireGamePath(game)) return;
        var entry = await EnsureLocalAsync(offer);
        if (entry is null) return;

        var ok = _dialogs.Confirm("به‌روزرسانی فارسی‌ساز",
            $"«{offer.Name}» از نسخه {old.PatchVersion} به {entry.Manifest.Version} به‌روزرسانی شود؟\n" +
            "ابتدا نسخه فعلی حذف و فایل‌های اصلی بازی از نسخه پشتیبان بازگردانده می‌شوند، سپس نسخه جدید (با پشتیبان‌گیری تازه) نصب می‌شود. " +
            "اگر نصب نسخه جدید ناموفق باشد، بازی در حالت اصلی باقی می‌ماند.",
            "به‌روزرسانی");
        if (!ok) return;

        UninstallResult? res = null;
        if (!await _host.RunAsync("حذف نسخه قبلی",
                async (p, ct) => res = await _svc.UninstallAsync(old, new UninstallOptions { Confirmed = true }, p, ct))) return;
        if (res!.Preserved.Count > 0)
            _dialogs.ShowMessage("توجه", "برخی فایل‌ها بعد از نصب قبلی تغییر کرده بودند و حفظ شدند؛ ممکن است نصب نسخه جدید به همین دلیل رد شود.",
                MessageKind.Warning, res.Preserved);
        await InstallCoreAsync(offer, entry, game, confirmStart: false);
    }

    public async Task UninstallAsync(InstallRecord rec)
    {
        var gameName = _svc.Catalog.Find(rec.GameId)?.DisplayName ?? rec.GameId;
        UninstallPlan? plan = null;
        if (!await _host.RunAsync("بررسی حذف", async (p, ct) => plan = await _svc.PlanUninstallAsync(rec, false, ct), cancellable: false)) return;

        if (!plan!.CanProceed)
        {
            if (plan.Blocking.Any(b => b.Code == ErrorCode.InvalidGameFolder))
            {
                if (_dialogs.Confirm("پوشه بازی پیدا نشد",
                        $"پوشه «{gameName}» دیگر وجود ندارد. فقط ثبت این نصب و نسخه‌های پشتیبان آن پاک شود؟ هیچ فایلی از بازی تغییر نمی‌کند.",
                        "پاک‌کردن ثبت نصب", danger: true))
                {
                    _svc.ForgetInstall(rec);
                    _host.Notify($"ثبت نصب «{rec.PatchName}» پاک شد.");
                }
                return;
            }
            _dialogs.ShowMessage("حذف ممکن نیست", plan.Blocking[0].Message, MessageKind.Error, plan.Blocking.Skip(1).Select(b => b.Message).ToList());
            return;
        }

        var details = plan.Items.Select(i => $"{StepLabel(i.Step)}: {i.Target}").ToList();
        if (!_dialogs.Confirm("حذف فارسی‌ساز",
                $"«{rec.PatchName}» (نسخه {rec.PatchVersion}) از «{gameName}» حذف و فایل‌های اصلی بازی بازگردانده شوند؟",
                "حذف و بازگردانی", danger: true, details: details)) return;

        var restoreModified = false;
        if (plan.ModifiedCount > 0)
        {
            var modified = plan.Items.Where(i => i.Step == UninstallStep.PreserveModified).Select(i => i.Target).ToList();
            restoreModified = _dialogs.Confirm("فایل‌های تغییرکرده بعد از نصب",
                $"{modified.Count} فایل بعد از نصب فارسی‌ساز تغییر کرده‌اند (مثلاً به‌روزرسانی بازی یا ویرایش شما) و به‌صورت پیش‌فرض دست‌نخورده می‌مانند.\n" +
                "آیا می‌خواهید این فایل‌ها هم با نسخه اصلی (قدیمی) جایگزین شوند؟ معمولاً لازم نیست و ممکن است تغییرات جدید را از بین ببرد.",
                "بله، جایگزین شوند", "نه، حفظ شوند", danger: true, details: modified);
        }

        UninstallResult? result = null;
        var ok = await _host.RunAsync("حذف فارسی‌ساز",
            async (p, ct) => result = await _svc.UninstallAsync(rec, new UninstallOptions { Confirmed = true, RestoreModifiedFiles = restoreModified }, p, ct));
        if (!ok) return;
        _host.Notify($"«{rec.PatchName}» حذف شد.");
        _dialogs.ShowMessage("حذف انجام شد",
            $"{result!.Restored.Count} فایل اصلی بازگردانده شد، {result.Deleted.Count} فایل افزوده‌شده حذف شد" +
            (result.Preserved.Count > 0 ? $" و {result.Preserved.Count} فایل تغییرکرده حفظ شد." : "."),
            MessageKind.Success, result.Preserved.Count > 0 ? result.Preserved : null);
    }

    public Task RemoveFromLibraryAsync(PatchOffer offer)
    {
        if (offer.Local is not { } local) return Task.CompletedTask;
        if (offer.Installed is not null)
        {
            _dialogs.ShowMessage("حذف ممکن نیست", "این فارسی‌ساز نصب شده است. ابتدا آن را حذف کنید.", MessageKind.Warning);
            return Task.CompletedTask;
        }
        if (_dialogs.Confirm("حذف از کتابخانه", $"فایل بسته «{offer.Name}» از کتابخانه برنامه پاک شود؟ (به بازی دست نمی‌زند)", "حذف", danger: true))
        {
            _svc.Library.Remove(local);
            _host.Notify($"بسته «{offer.Name}» از کتابخانه حذف شد.");
        }
        return Task.CompletedTask;
    }

    // ---------- internals ----------

    bool RequireGamePath(GameDefinition game)
    {
        if (_svc.GetGameState(game).IsReady) return true;
        _dialogs.ShowMessage("مسیر بازی مشخص نیست",
            $"ابتدا در صفحه «بازی‌ها» مسیر نصب «{game.DisplayName}» را مشخص کنید.", MessageKind.Warning);
        return false;
    }

    async Task<LibraryEntry?> EnsureLocalAsync(PatchOffer offer)
    {
        if (offer.Remote is null) return offer.Local;
        LibraryEntry? entry = null;
        return await _host.RunAsync("دریافت فارسی‌ساز از GitHub", async (p, ct) => entry = await _svc.EnsureLocalAsync(offer, p, ct)) ? entry : null;
    }

    async Task InstallCoreAsync(PatchOffer offer, LibraryEntry entry, GameDefinition game, bool confirmStart)
    {
        PreflightReport? report = null;
        if (!await _host.RunAsync("بررسی سازگاری", async (p, ct) => report = await _svc.PreflightAsync(entry, ct), cancellable: false)) return;

        if (!report!.CanInstall)
        {
            var errors = report.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message).ToList();
            _dialogs.ShowMessage("نصب ممکن نیست", errors[0], MessageKind.Error, errors.Skip(1).ToList());
            return;
        }

        var options = new InstallOptions();
        var notes = report.Issues.Where(i => i.Severity != IssueSeverity.Error).Select(i => i.Message).ToList();
        if (confirmStart)
        {
            if (report.GameVersion is not null) notes.Insert(0, $"نسخه شناسایی‌شده بازی: {report.GameVersion}");
            if (!_dialogs.Confirm("نصب فارسی‌ساز",
                    $"«{entry.Manifest.Name}» نسخه {entry.Manifest.Version} روی «{game.DisplayName}» نصب شود؟\n" +
                    "پیش از هر تغییر از فایل‌های اصلی نسخه پشتیبان تهیه می‌شود و هر زمان می‌توانید فارسی‌ساز را حذف و نسخه اصلی را بازگردانید.",
                    "نصب", details: notes.Count > 0 ? notes : null)) return;
        }
        if (report.HasExecutableContent)
        {
            if (!_dialogs.Confirm("هشدار: بسته شامل فایل اجرایی است",
                    "این بسته فایل اجرایی یا کتابخانه (مثل exe یا dll) در پوشه بازی قرار می‌دهد. برنامه آن‌ها را اجرا نمی‌کند، اما بازی ممکن است بارگذاری‌شان کند. فقط اگر به سازنده اعتماد دارید ادامه دهید.",
                    "اعتماد دارم، ادامه بده", "انصراف", danger: true)) return;
            options.AllowExecutableContent = true;
        }
        if (report.IsUnverified)
        {
            if (!_dialogs.Confirm("سازگاری قابل اثبات نیست",
                    "این بسته نسخه سازگار محدود و قابل راستی‌آزمایی یا هش فایل‌های اصلی را ندارد؛ در نتیجه سازگاری دقیق با نسخه بازی شما قابل اثبات نیست. پیش از نصب از فایل‌های اصلی نسخه پشتیبان تهیه می‌شود، اما ادامه با مسئولیت شماست.",
                    "ادامه می‌دهم", "انصراف", danger: true)) return;
            options.AllowUnverifiedCompatibility = true;
        }

        if (!await _host.RunAsync("نصب فارسی‌ساز", (p, ct) => _svc.InstallAsync(entry, options, p, ct))) return;
        _host.Notify($"«{entry.Manifest.Name}» نصب شد.");
        _dialogs.ShowMessage("نصب انجام شد", $"«{entry.Manifest.Name}» با موفقیت روی «{game.DisplayName}» نصب شد.", MessageKind.Success);
    }

    static string StepLabel(UninstallStep s) => s switch
    {
        UninstallStep.Restore => "بازگردانی نسخه اصلی",
        UninstallStep.RestoreModified => "بازگردانی اجباری نسخه اصلی",
        UninstallStep.Delete => "حذف فایل افزوده‌شده",
        UninstallStep.PreserveModified => "حفظ (تغییرکرده)",
        _ => "بدون تغییر",
    };
}
