using SonicHotspot.Core;

namespace SonicHotspot.Presentation;

/// <summary>
/// Runs one long operation at a time, drives the progress overlay and turns every failure into a Persian dialog.
/// This is the single place where exceptions are caught for the UI.
/// </summary>
public sealed class OperationHost : ObservableObject
{
    readonly IDialogService _dialogs;
    readonly OperationLog _log;
    CancellationTokenSource? _cts;
    bool _isBusy, _canCancel;
    string _title = "", _message = "", _status = "";
    double _percent;

    public OperationHost(IDialogService dialogs, OperationLog log)
    {
        _dialogs = dialogs;
        _log = log;
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy && CanCancel);
    }

    public const string AccessDeniedHelp =
        "برنامه اجازه نوشتن در پوشه بازی را ندارد (معمولاً بازی‌های داخل Program Files). برنامه را با کلیک راست و «Run as administrator» اجرا کنید یا مجوز پوشه بازی را اصلاح کنید. اگر عملیاتی نیمه‌کاره مانده بود، برنامه آن را بازگردانده است.";

    public RelayCommand CancelCommand { get; }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public bool CanCancel { get => _canCancel; private set => Set(ref _canCancel, value); }
    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Message { get => _message; private set => Set(ref _message, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    /// <summary>Short result line shown in the status bar.</summary>
    public string StatusMessage { get => _status; private set => Set(ref _status, value); }

    public void Notify(string message) => StatusMessage = message;

    /// <returns>true when the work completed; false if it was refused (busy), cancelled or failed (already reported to the user).</returns>
    public async Task<bool> RunAsync(string title, Func<IProgress<OperationProgress>, CancellationToken, Task> work, bool cancellable = true)
    {
        if (IsBusy) return false;
        _cts = new CancellationTokenSource();
        Title = title; Message = "لطفاً صبر کنید…"; Percent = 0; CanCancel = cancellable; IsBusy = true;
        CommandBase.RaiseAll();
        var progress = new Progress<OperationProgress>(p => { Percent = p.Percent; Message = p.Message; });
        try
        {
            await work(progress, _cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            _log.Info($"«{title}» لغو شد.");
            StatusMessage = $"«{title}» لغو شد.";
            _dialogs.ShowMessage("لغو شد", $"«{title}» لغو شد. اگر تغییری در فایل‌ها شروع شده بود، به حالت قبل بازگردانده شده است.", MessageKind.Info);
            return false;
        }
        catch (SonicException ex)
        {
            _log.Error($"{title}: {ex.Message}", ex);
            StatusMessage = $"خطا: {title}";
            _dialogs.ShowMessage("خطا", ex.Message, MessageKind.Error);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Error($"{title}: دسترسی نوشتن ممکن نبود", ex);
            StatusMessage = $"خطا: {title}";
            _dialogs.ShowMessage("دسترسی به پوشه بازی ممکن نیست", AccessDeniedHelp, MessageKind.Error);
            return false;
        }
        catch (IOException ex)
        {
            _log.Error($"{title}: خطای فایل", ex);
            StatusMessage = $"خطا: {title}";
            _dialogs.ShowMessage("خطای فایل", $"فایل یا پوشه در حال استفاده است یا در دسترس نیست (مثلاً بازی یا آنتی‌ویروس آن را باز کرده). بازی و برنامه‌های مرتبط را ببندید و دوباره تلاش کنید.\n\n{ex.Message}", MessageKind.Error);
            return false;
        }
        catch (Exception ex)
        {
            _log.Error($"خطای غیرمنتظره در «{title}»", ex);
            StatusMessage = $"خطا: {title}";
            _dialogs.ShowMessage("خطای غیرمنتظره", $"«{title}» با خطا مواجه شد: {ex.Message}\nجزئیات در صفحه «گزارش‌ها» ثبت شده است.", MessageKind.Error);
            return false;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsBusy = false;
            CommandBase.RaiseAll();
        }
    }
}
