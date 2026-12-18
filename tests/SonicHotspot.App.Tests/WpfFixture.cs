using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Xunit;
using WpfApp = SonicHotspot.App.App;

namespace SonicHotspot.App.Tests;

/// <summary>One STA thread with the real Application (App.xaml resources, themes, fonts) shared by all UI tests.</summary>
public sealed class WpfFixture : IDisposable
{
    readonly Thread _thread;
    readonly StringBuilder _bindingLog = new();

    public Dispatcher Dispatcher { get; private set; } = null!;

    public WpfFixture()
    {
        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() =>
        {
            var app = new WpfApp();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // collect WPF data-binding diagnostics (e.g. "BindingExpression path error: 'X' property not found")
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener(_bindingLog));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;

            Dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.IsBackground = true;
        _thread.Name = "WPF-UI-tests";
        _thread.Start();
        ready.Wait();
    }

    public string BindingLog { get { lock (_bindingLog) return _bindingLog.ToString(); } }

    public void ClearBindingLog() { lock (_bindingLog) _bindingLog.Clear(); }

    /// <summary>Runs async test code on the UI thread (so awaits resume there, like in the real app).</summary>
    public Task RunAsync(Func<Task> work) => Dispatcher.InvokeAsync(work).Task.Unwrap();

    public void Dispose()
    {
        Dispatcher.InvokeShutdown();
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
