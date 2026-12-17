using System.Windows.Input;

namespace SonicHotspot.Presentation;

/// <summary>All commands register weakly so <see cref="RaiseAll"/> can refresh every button after a busy-state change.</summary>
public abstract class CommandBase : ICommand
{
    static readonly List<WeakReference<CommandBase>> All = new();

    /// <summary>Last-resort handler for exceptions escaping an async command (set by the app: log + dialog).</summary>
    public static Action<Exception>? UnhandledError { get; set; }

    protected CommandBase() { lock (All) All.Add(new WeakReference<CommandBase>(this)); }

    public event EventHandler? CanExecuteChanged;
    public abstract bool CanExecute(object? parameter);
    public abstract void Execute(object? parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    public static void RaiseAll()
    {
        List<CommandBase> live = new();
        lock (All)
        {
            All.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in All) if (w.TryGetTarget(out var c)) live.Add(c);
        }
        foreach (var c in live) c.RaiseCanExecuteChanged();
    }

    protected static void Report(Exception ex)
    {
        if (UnhandledError is { } h) h(ex); else throw new InvalidOperationException("Unhandled command error", ex);
    }
}

public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : CommandBase
{
    public override bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public override void Execute(object? parameter) { if (CanExecute(parameter)) execute(); }
}

public sealed class RelayCommand<T>(Action<T?> execute, Func<T?, bool>? canExecute = null) : CommandBase
{
    public override bool CanExecute(object? parameter) => canExecute?.Invoke(parameter is T t ? t : default) ?? true;
    public override void Execute(object? parameter) { if (CanExecute(parameter)) execute(parameter is T t ? t : default); }
}

public sealed class AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null) : CommandBase
{
    bool _running;
    public override bool CanExecute(object? parameter) => !_running && (canExecute?.Invoke() ?? true);

    public async Task ExecuteAsync()
    {
        if (!CanExecute(null)) return;
        _running = true; RaiseCanExecuteChanged();
        try { await execute(); }
        finally { _running = false; RaiseCanExecuteChanged(); }
    }

    public override async void Execute(object? parameter)
    {
        try { await ExecuteAsync(); } catch (Exception ex) { Report(ex); }
    }
}

public sealed class AsyncRelayCommand<T>(Func<T?, Task> execute, Func<T?, bool>? canExecute = null) : CommandBase
{
    bool _running;
    public override bool CanExecute(object? parameter) => !_running && (canExecute?.Invoke(parameter is T t ? t : default) ?? true);

    public async Task ExecuteAsync(T? parameter)
    {
        if (!CanExecute(parameter)) return;
        _running = true; RaiseCanExecuteChanged();
        try { await execute(parameter); }
        finally { _running = false; RaiseCanExecuteChanged(); }
    }

    public override async void Execute(object? parameter)
    {
        try { await ExecuteAsync(parameter is T t ? t : default); } catch (Exception ex) { Report(ex); }
    }
}
