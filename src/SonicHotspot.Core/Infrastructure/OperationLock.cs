namespace SonicHotspot.Core;

/// <summary>Cross-process exclusive lock so two operations never touch the same game at once.</summary>
public sealed class OperationLock : IDisposable
{
    readonly FileStream _fs;
    OperationLock(FileStream fs) => _fs = fs;

    public static OperationLock Acquire(string lockFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lockFile)!);
        try
        {
            var fs = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return new OperationLock(fs);
        }
        catch (IOException ex)
        {
            throw new SonicException(ErrorCode.Busy, "عملیات دیگری روی این بازی در حال انجام است. چند لحظه بعد دوباره تلاش کنید.", ex);
        }
    }

    public void Dispose() => _fs.Dispose();
}
