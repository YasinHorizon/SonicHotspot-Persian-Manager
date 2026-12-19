using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using SonicHotspot.App.Services;
using SonicHotspot.Core;
using SonicHotspot.Presentation;

namespace SonicHotspot.App;

public partial class App : Application
{
    Mutex? _singleInstance;
    ManagerService? _svc;

    public static bool IsDarkTheme { get; private set; } = true;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // one instance only: two processes must never patch the same game at once
        _singleInstance = new Mutex(true, @"Local\SonicHotspot.PersianManager", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("Sonic Hotspot Persian Manager از قبل در حال اجراست.", "Sonic Hotspot Persian Manager",
                MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Shutdown();
            return;
        }

        var dialogs = new DialogService();
        try
        {
            _svc = new ManagerService(AppPaths.Resolve(Path.GetDirectoryName(Environment.ProcessPath)), GetVersion());
        }
        catch (Exception ex) when (ex is SonicException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("راه‌اندازی برنامه ناموفق بود:\n" + ex.Message, "Sonic Hotspot Persian Manager",
                MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Shutdown(1);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        CommandBase.UnhandledError = ex => Report(dialogs, ex);

        var vm = new MainViewModel(_svc, dialogs, new ShellService());
        ApplyTheme(_svc.Settings.Current.Theme);
        vm.Settings.ThemeChanged += ApplyTheme;

        var window = new MainWindow { DataContext = vm };
        window.ContentRendered += async (_, _) =>
        {
            try { await vm.InitializeAsync(); }
            catch (Exception ex) { Report(dialogs, ex); }
        };
        MainWindow = window;
        window.Show();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Always mark the dispatcher exception handled before reporting it. Reporting itself
        // must never throw and replace the exception that brought us here.
        e.Handled = true;
        try
        {
            Report(new DialogService(), e.Exception);
        }
        catch (Exception reportError)
        {
            var combined = new AggregateException("The application failed while reporting an unhandled UI exception.", e.Exception, reportError);
            try { _svc?.Log.Error("خطا هنگام گزارش خطای مدیریت‌نشده", combined); } catch { /* last-resort logging must not crash the dispatcher */ }
            System.Diagnostics.Trace.WriteLine(combined);
            try
            {
                MessageBox.Show("برنامه با خطای غیرمنتظره روبه‌رو شد:\n" + e.Exception.Message,
                    "Sonic Hotspot Persian Manager", MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK,
                    MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            }
            catch { /* the desktop may be shutting down */ }
        }
    }

    void Report(IDialogService dialogs, Exception ex)
    {
        _svc?.Log.Error("خطای مدیریت‌نشده", ex);
        dialogs.ShowMessage("خطای غیرمنتظره",
            "برنامه با یک خطای غیرمنتظره روبه‌رو شد، اما فایل‌های بازی تغییری نکرده‌اند مگر آنکه عملیاتی کامل شده باشد. جزئیات در صفحه «گزارش‌ها» ثبت شد.\n\n" + ex.Message,
            MessageKind.Error);
    }

    public static void ApplyTheme(string theme)
    {
        IsDarkTheme = theme != "light";
        // Always resolve theme dictionaries from this assembly. A relative URI such as
        // "Themes/Dark.xaml" is resolved against the host application; this breaks when the
        // WPF app is hosted by the separate UI-test assembly.
        var assemblyName = typeof(App).Assembly.GetName().Name
            ?? throw new InvalidOperationException("Could not determine the WPF resource assembly name.");
        var themeFile = IsDarkTheme ? "Dark.xaml" : "Light.xaml";
        var uri = new Uri($"pack://application:,,,/{assemblyName};component/Themes/{themeFile}", UriKind.Absolute);
        Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = uri };
        if (Current.MainWindow is { } w) WindowChrome.ApplyTheme(w, IsDarkTheme);
    }

    static string GetVersion()
    {
        var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";
        var plus = info.IndexOf('+');
        return plus > 0 ? info[..plus] : info;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
