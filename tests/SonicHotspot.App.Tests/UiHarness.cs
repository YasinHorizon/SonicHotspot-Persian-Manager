using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SonicHotspot.Core;
using SonicHotspot.Presentation;
using WpfApp = SonicHotspot.App.App;

namespace SonicHotspot.App.Tests;

sealed class FakeProcess : IProcessChecker
{
    public bool IsRunning(GameDefinition game, string gamePath) => false;
}

sealed class FakeVersions : IGameVersionReader
{
    public string? ReadVersion(string exePath) => "1.0.0";
}

sealed class FakeShell : IShellService
{
    public void OpenFolder(string path) { }
    public void RevealFile(string path) { }
    public void OpenUrl(string url) { }
    public void CopyText(string text) { }
}

/// <summary>Answers every confirmation with "yes" and records messages (the real DialogService would block on a window).</summary>
sealed class FakeDialogs : IDialogService
{
    public List<(string Title, MessageKind Kind)> Messages { get; } = new();
    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, IReadOnlyList<string>? details = null) => Messages.Add((title, kind));
    public bool Confirm(string title, string message, string confirmText = "تأیید", string cancelText = "انصراف", bool danger = false, IReadOnlyList<string>? details = null) => true;
    public string? PickFolder(string title) => null;
    public string? PickFile(string title, string filter) => null;
}

/// <summary>A real MainWindow + MainViewModel over a throw-away data folder, a fake game folder and two sample packages.</summary>
sealed class UiHarness : IDisposable
{
    public string Root { get; }
    public string GameDir { get; }
    public ManagerService Svc { get; }
    public MainViewModel Vm { get; }
    public MainWindow Window { get; }
    public FakeDialogs Dialogs { get; } = new();

    UiHarness(string root)
    {
        Root = root;
        var appData = Path.Combine(root, "appdata");
        Directory.CreateDirectory(Path.Combine(appData, "games.d"));
        File.WriteAllText(Path.Combine(appData, "games.d", "test.json"),
            "{ \"id\": \"sonic-test\", \"name\": \"Sonic Test\", \"nameFa\": \"سونیک تست\", \"executableNames\": [\"SonicTest.exe\"], \"accentColor\": \"#2D8CFF\" }");

        GameDir = Path.Combine(root, "game");
        Directory.CreateDirectory(Path.Combine(GameDir, "data"));
        File.WriteAllText(Path.Combine(GameDir, "SonicTest.exe"), "exe");
        File.WriteAllText(Path.Combine(GameDir, "data", "fa.bin"), "original");

        Svc = new ManagerService(new AppPaths(appData), "1.0.0", new ManagerServiceOptions
        {
            Process = new FakeProcess(), Versions = new FakeVersions(), Sources = new LocatorSources(),
        });
        Svc.SetGamePath("sonic-test", GameDir);
        Svc.ImportPackage(BuildPackage(Path.Combine(root, "fa-test.zip"), "fa-test", "1.0.0", "replace", "data/fa.bin"));
        Svc.ImportPackage(BuildPackage(Path.Combine(root, "fa-extra.zip"), "fa-extra", "2.0.0", "add", "data/extra/extra.txt"));

        WpfApp.ApplyTheme("dark");
        Vm = new MainViewModel(Svc, Dialogs, new FakeShell());
        Window = new MainWindow
        {
            DataContext = Vm, Width = 1180, Height = 760,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 20, Top = 20, ShowActivated = false,
        };
        Window.Show();
    }

    /// <summary>Must be called on the UI thread.</summary>
    public static UiHarness Create() => new(Path.Combine(Path.GetTempPath(), "sfa-ui-" + Guid.NewGuid().ToString("N")));

    static string BuildPackage(string zipPath, string id, string version, string action, string target)
    {
        var payload = Encoding.UTF8.GetBytes("persian-content-" + id);
        var sha = Convert.ToHexStringLower(SHA256.HashData(payload));
        var manifest = $$"""
            {
              "schemaVersion": 1, "id": "{{id}}", "name": "فارسی‌ساز {{id}}", "version": "{{version}}", "gameId": "sonic-test",
              "description": "بسته آزمایشی برای آزمون رابط کاربری", "author": "Sonic Hotspot",
              "files": [ { "source": "files/payload.bin", "target": "{{target}}", "action": "{{action}}", "sha256": "{{sha}}" } ]
            }
            """;
        using var fs = new FileStream(zipPath, FileMode.Create);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        Add(zip, "manifest.json", Encoding.UTF8.GetBytes(manifest));
        Add(zip, "files/payload.bin", payload);
        return zipPath;
    }

    static void Add(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data, 0, data.Length);
    }

    /// <summary>Lets pending UI work (template loading, layout, bindings) finish.</summary>
    public static async Task Idle()
    {
        await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    public async Task GoTo(string key)
    {
        await Vm.NavigateAsync(key);
        await Idle();
        Window.UpdateLayout();
    }

    public ContentControl PageHost => (ContentControl)Window.FindName("PageHost");

    public IEnumerable<T> Find<T>() where T : DependencyObject => Descendants<T>(Window);

    public static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    public static void SavePng(FrameworkElement element, string path)
    {
        var w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(element);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public void Dispose()
    {
        Window.Close();
        try { Directory.Delete(Root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
