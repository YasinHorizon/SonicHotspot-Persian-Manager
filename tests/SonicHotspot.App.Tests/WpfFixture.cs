using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Xunit;

namespace SonicHotspot.App.Tests;

/// <summary>One STA dispatcher with the application's real resource dictionaries, but without
/// starting the production App.OnStartup pipeline or its modal startup/error dialogs.</summary>
public sealed class WpfFixture : IDisposable
{
    readonly Thread _thread;
    readonly StringBuilder _bindingLog = new();
    readonly List<Exception> _dispatcherExceptions = new();
    readonly object _exceptionLock = new();

    public Dispatcher Dispatcher { get; private set; } = null!;

    public WpfFixture()
    {
        using var ready = new ManualResetEventSlim(false);
        Exception? startupError = null;
        _thread = new Thread(() =>
        {
            try
            {
                // A plain Application provides the same WPF resource environment while avoiding
                // App.OnStartup, which starts the real manager and installs modal error handlers.
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/SonicHotspotPersianManager;component/Themes/Dark.xaml", UriKind.Relative)
                });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/SonicHotspotPersianManager;component/Themes/Styles.xaml", UriKind.Relative)
                });

                // Collect WPF data-binding diagnostics (e.g. missing ViewModel properties).
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener(_bindingLog));
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

                Dispatcher = Dispatcher.CurrentDispatcher;
                Dispatcher.UnhandledException += OnDispatcherUnhandledException;
                ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                startupError = ex;
                ready.Set();
            }
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.IsBackground = true;
        _thread.Name = "WPF-UI-tests";
        _thread.Start();
        ready.Wait();
        if (startupError is not null) ExceptionDispatchInfo.Capture(startupError).Throw();
    }

    void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        lock (_exceptionLock) _dispatcherExceptions.Add(e.Exception);
        // Keep the test host alive long enough to return the original exception to xUnit.
        // RunAsync rethrows it at the test boundary, so dispatcher errors cannot be hidden.
        e.Handled = true;
    }

    public string BindingLog { get { lock (_bindingLog) return _bindingLog.ToString(); } }

    public void ClearBindingLog() { lock (_bindingLog) _bindingLog.Clear(); }

    /// <summary>Runs async test code on the UI thread and surfaces any unhandled dispatcher exception to xUnit.</summary>
    public Task RunAsync(Func<Task> work) => Dispatcher.InvokeAsync(async () =>
    {
        ThrowPendingDispatcherExceptions();

        Exception? workError = null;
        try { await work(); }
        catch (Exception ex) { workError = ex; }

        List<Exception> dispatcherErrors;
        lock (_exceptionLock)
        {
            dispatcherErrors = _dispatcherExceptions.ToList();
            _dispatcherExceptions.Clear();
        }

        if (workError is not null && dispatcherErrors.Count > 0)
            throw new AggregateException("The UI test and WPF dispatcher both reported errors.", new[] { workError! }.Concat(dispatcherErrors));
        if (dispatcherErrors.Count == 1) ExceptionDispatchInfo.Capture(dispatcherErrors[0]).Throw();
        if (dispatcherErrors.Count > 1) throw new AggregateException("Unhandled WPF dispatcher exceptions.", dispatcherErrors);
        if (workError is not null) ExceptionDispatchInfo.Capture(workError).Throw();
    }).Task.Unwrap();

    void ThrowPendingDispatcherExceptions()
    {
        List<Exception> pending;
        lock (_exceptionLock)
        {
            pending = _dispatcherExceptions.ToList();
            _dispatcherExceptions.Clear();
        }
        if (pending.Count == 1) ExceptionDispatchInfo.Capture(pending[0]).Throw();
        if (pending.Count > 1) throw new AggregateException("Unhandled WPF dispatcher exceptions occurred before the test began.", pending);
    }

    public void Dispose()
    {
        if (Dispatcher is not null && !Dispatcher.HasShutdownStarted) Dispatcher.InvokeShutdown();
        _thread.Join(3000);
    }

    sealed class BindingListener(StringBuilder sb) : TraceListener
    {
        public override void Write(string? message) { lock (sb) sb.Append(message); }
        public override void WriteLine(string? message) { lock (sb) sb.AppendLine(message); }
    }
}

[CollectionDefinition("wpf")]
public sealed class WpfCollection : ICollectionFixture<WpfFixture> { }
