namespace SonicHotspot.Core;

public enum LogSeverity { Info, Warning, Error }

public sealed record LogEntry(DateTimeOffset Time, LogSeverity Severity, string Message, string? Details = null);

/// <summary>Thread-safe operation log: daily log file + in-memory ring buffer for the UI error report.</summary>
public sealed class OperationLog
{
    readonly string? _dir;
    readonly object _gate = new();
    readonly List<LogEntry> _recent = new();
    const int MaxRecent = 1000;

    public event EventHandler<LogEntry>? Written;

    public OperationLog(string? logsDir = null) => _dir = logsDir;

    public void Info(string message) => Write(LogSeverity.Info, message);
    public void Warn(string message) => Write(LogSeverity.Warning, message);
    public void Error(string message, Exception? ex = null) => Write(LogSeverity.Error, message, ex);

    public void Write(LogSeverity severity, string message, Exception? ex = null)
    {
        var entry = new LogEntry(DateTimeOffset.Now, severity, message, ex?.ToString());
        lock (_gate)
        {
            _recent.Add(entry);
            if (_recent.Count > MaxRecent) _recent.RemoveRange(0, _recent.Count - MaxRecent);
            if (_dir is not null)
            {
                try
                {
                    Directory.CreateDirectory(_dir);
                    var file = Path.Combine(_dir, $"{entry.Time:yyyy-MM-dd}.log");
                    var line = $"{entry.Time:HH:mm:ss.fff} [{severity}] {message}" + (entry.Details is null ? "" : Environment.NewLine + entry.Details);
                    File.AppendAllText(file, line + Environment.NewLine);
                }
                catch (IOException) { /* logging must never break an operation */ }
                catch (UnauthorizedAccessException) { }
            }
        }
        Written?.Invoke(this, entry);
    }

    public IReadOnlyList<LogEntry> Recent(int max = 500, bool errorsAndWarningsOnly = false)
    {
        lock (_gate)
        {
            IEnumerable<LogEntry> q = _recent;
            if (errorsAndWarningsOnly) q = q.Where(e => e.Severity != LogSeverity.Info);
            return q.TakeLast(max).ToList();
        }
    }
}
