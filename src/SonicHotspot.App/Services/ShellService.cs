using System.Diagnostics;
using System.IO;
using System.Windows;
using SonicHotspot.Presentation;

namespace SonicHotspot.App.Services;

public sealed class ShellService : IShellService
{
    public void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        Start("explorer.exe", $"\"{path.Replace("\"", "")}\"");
    }

    public void RevealFile(string path)
    {
        if (File.Exists(path)) Start("explorer.exe", $"/select,\"{path.Replace("\"", "")}\"");
        else if (Directory.Exists(path)) OpenFolder(path);
    }

    public void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    public void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.COMException) { /* clipboard busy */ }
    }

    static void Start(string exe, string args)
    {
        try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
