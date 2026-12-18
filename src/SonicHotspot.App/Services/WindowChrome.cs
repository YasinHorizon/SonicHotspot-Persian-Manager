using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SonicHotspot.App.Services;

/// <summary>Makes the native title bar follow the app theme (Windows 10 2004+ / 11). Silently does nothing elsewhere.</summary>
public static class WindowChrome
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    const int UseImmersiveDarkMode = 20;      // Windows 10 2004+ / 11
    const int UseImmersiveDarkModeBefore20H1 = 19; // Windows 10 1809–1909

    public static void ApplyTheme(Window window, bool dark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == 0) return;
            var v = dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, ref v, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, UseImmersiveDarkModeBefore20H1, ref v, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }
}
