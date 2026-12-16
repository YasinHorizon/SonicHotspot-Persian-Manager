using System.Diagnostics;

namespace SonicHotspot.Core;

public interface IProcessChecker { bool IsRunning(GameDefinition game, string gamePath); }

/// <summary>Refuses to touch game files while the game is running (locked files, half-patched state).</summary>
public sealed class ProcessChecker : IProcessChecker
{
    public bool IsRunning(GameDefinition game, string gamePath)
    {
        var root = Path.GetFullPath(gamePath);
        foreach (var exe in game.ExecutableNames)
        {
            var name = Path.GetFileNameWithoutExtension(exe);
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); }
            catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException) { continue; }
            foreach (var p in procs)
            {
                try
                {
                    var file = p.MainModule?.FileName;
                    if (file is null || PathGuard.IsInside(root, Path.GetFullPath(file))) return true;
                }
                catch (Exception) { return true; /* cannot inspect → assume it is the game */ }
                finally { p.Dispose(); }
            }
        }
        return false;
    }
}
