using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using SonicHotspot.App.Views;
using SonicHotspot.App.Services;
using SonicHotspot.Core;
using SonicHotspot.Presentation;
using Xunit;
using WpfApp = SonicHotspot.App.App;

namespace SonicHotspot.App.Tests;

/// <summary>
/// Runs the real WPF window on Windows: every page, every button, theme switch, real clicks through the real core,
/// and writes PNG screenshots (CI uploads them as an artifact).
/// </summary>
[Collection("wpf")]
public class UiSmokeTests(WpfFixture fx)
{
    static readonly Dictionary<string, string> ExpectedView = new()
    {
        ["dashboard"] = nameof(DashboardView), ["games"] = nameof(GamesView), ["available"] = nameof(AvailablePatchesView),
        ["installed"] = nameof(InstalledView), ["backups"] = nameof(BackupsView), ["settings"] = nameof(SettingsView),
        ["updates"] = nameof(UpdatesView), ["log"] = nameof(LogView), ["about"] = nameof(AboutView),
    };

    static string ScreenshotDir => Environment.GetEnvironmentVariable("SONIC_SCREENSHOTS") ?? Path.Combine(Path.GetTempPath(), "sonic-screens");

    static async Task WaitUntil(Func<bool> condition, int seconds = 15)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("condition not reached in time");
            await Task.Delay(50);
        }
    }

    static void Click(Button button)
    {
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }

    [Fact(Timeout = 120_000)]
    public async Task Persian_font_resolves_to_Vazirmatn_and_has_Persian_glyphs()
    {
        await fx.RunAsync(() =>
        {
            var family = (FontFamily)Application.Current.FindResource("AppFont");
            var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Assert.True(typeface.TryGetGlyphTypeface(out var glyphs));
            Assert.Contains(glyphs.FamilyNames.Values, n => n.Contains("Vazirmatn"));
            Assert.True(glyphs.CharacterToGlyphMap.ContainsKey(0x0645)); // م
            return Task.CompletedTask;
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task All_nine_pages_load_their_real_view_without_binding_path_errors()
    {
        fx.ClearBindingLog();
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            Assert.Equal(9, h.Vm.Pages.Count);
            foreach (var page in h.Vm.Pages)
            {
                await h.GoTo(page.Key);
                var views = UiHarness.Descendants<UserControl>(h.PageHost).Select(u => u.GetType().Name).ToList();
                Assert.Contains(ExpectedView[page.Key], views);
            }
            await h.GoTo("games");
            await h.Vm.Games.OpenGameAsync("sonic-test");
            await UiHarness.Idle();
            h.Window.UpdateLayout();
            Assert.True(h.Vm.Games.IsDetailOpen);
            Assert.NotEmpty(h.Vm.Games.Detail!.Patches);
        });
        Assert.DoesNotContain("BindingExpression path error", fx.BindingLog);
    }

    [Fact(Timeout = 120_000)]
    public async Task Every_button_on_every_page_is_wired_to_a_command()
    {
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            var dead = new List<string>();
            foreach (var page in h.Vm.Pages)
            {
                await h.GoTo(page.Key);
                if (page.Key == "games")
                {
                    await h.Vm.Games.OpenGameAsync("sonic-test");
                    await UiHarness.Idle();
                    h.Window.UpdateLayout();
                }
                foreach (var b in h.Find<Button>().Where(b => b.Command is null))
                    dead.Add($"{page.Key}: «{b.Content}»");
            }
            Assert.True(dead.Count == 0, "Buttons without a command: " + string.Join(" | ", dead));
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task Theme_switch_changes_live_brushes_and_is_saved()
    {
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            h.Vm.Settings.ThemeChanged += WpfApp.ApplyTheme;
            try
            {
                h.Vm.Settings.IsDarkTheme = false;
                h.Vm.Settings.SaveCommand.Execute(null);
                await UiHarness.Idle();
                Assert.Equal(Color.FromRgb(0xF1, 0xF4, 0xFA), ((SolidColorBrush)h.Window.Background).Color);
                Assert.False(WpfApp.IsDarkTheme);
                Assert.Equal("light", new SettingsStore(h.Svc.Paths.SettingsFile).Current.Theme);

                h.Vm.Settings.IsDarkTheme = true;
                h.Vm.Settings.SaveCommand.Execute(null);
                await UiHarness.Idle();
                Assert.Equal(Color.FromRgb(0x0D, 0x12, 0x20), ((SolidColorBrush)h.Window.Background).Color);
                Assert.Equal("dark", new SettingsStore(h.Svc.Paths.SettingsFile).Current.Theme);
            }
            finally { WpfApp.ApplyTheme("dark"); }
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task Navigation_list_navigates_and_the_menu_collapses_on_narrow_windows()
    {
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            var nav = (ListBox)h.Window.FindName("NavList");
            nav.SelectedIndex = 3;
            await UiHarness.Idle();
            Assert.Equal("installed", h.Vm.Current.Key);

            h.Window.Width = 900;
            h.Window.UpdateLayout();
            await UiHarness.Idle();
            Assert.True(h.Vm.IsCompactNav);

            h.Window.Width = 1180;
            h.Window.UpdateLayout();
            await UiHarness.Idle();
            Assert.False(h.Vm.IsCompactNav);
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task Real_button_clicks_install_and_uninstall_a_patch_through_the_real_core()
    {
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            await h.GoTo("available");
            var install = h.Find<Button>().First(b => (b.Content as string) == "نصب" && b.IsVisible && b.IsEnabled);
            Click(install);
            await WaitUntil(() => h.Svc.Store.Get("sonic-test", "fa-extra") is not null || h.Svc.Store.Get("sonic-test", "fa-test") is not null);
            await WaitUntil(() => !h.Vm.Host.IsBusy);
            Assert.Contains(h.Dialogs.Messages, m => m.Kind == MessageKind.Success);

            await h.GoTo("installed");
            Assert.NotEmpty(h.Find<Button>().Where(b => (b.Content as string) == "حذف و بازگردانی" && b.IsVisible));
            var remove = h.Find<Button>().First(b => (b.Content as string) == "حذف و بازگردانی" && b.IsVisible && b.IsEnabled);
            Click(remove);
            await WaitUntil(() => h.Svc.Store.ListAll().Count == 0);
            await WaitUntil(() => !h.Vm.Host.IsBusy);
            Assert.Equal("original", File.ReadAllText(Path.Combine(h.GameDir, "data", "fa.bin")));
            Assert.False(File.Exists(Path.Combine(h.GameDir, "data", "extra", "extra.txt")));
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task Dialog_service_only_uses_a_main_window_after_it_is_shown()
    {
        await fx.RunAsync(() =>
        {
            var app = Application.Current;
            var previous = app.MainWindow;
            var candidate = new Window { Width = 240, Height = 120, ShowInTaskbar = false };
            var ownerProperty = typeof(DialogService).GetProperty("Owner", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(ownerProperty);

            try
            {
                app.MainWindow = candidate;
                Assert.Null(ownerProperty!.GetValue(null));

                candidate.Show();
                Assert.Same(candidate, ownerProperty.GetValue(null));
            }
            finally
            {
                candidate.Close();
                app.MainWindow = previous;
            }

            return Task.CompletedTask;
        });
    }

    [Fact(Timeout = 120_000)]
    public async Task Dialog_window_renders_every_kind_with_and_without_details()
    {
        await fx.RunAsync(async () =>
        {
            WpfApp.ApplyTheme("dark");
            var cases = new (MessageKind Kind, bool Danger, string[]? Details, string? Cancel)[]
            {
                (MessageKind.Info, false, null, null),
                (MessageKind.Success, false, null, null),
                (MessageKind.Warning, true, new[] { "فایل اول", "فایل دوم" }, "انصراف"),
                (MessageKind.Error, false, new[] { "جزئیات خطا" }, null),
            };
            var i = 0;
            foreach (var c in cases)
            {
                var w = new DialogWindow("عنوان آزمایشی", "این یک پیام آزمایشی فارسی است.", c.Kind, c.Details, "تأیید", c.Cancel, c.Danger);
                w.Show();
                await UiHarness.Idle();
                w.UpdateLayout();
                Assert.Equal("تأیید", ((Button)w.FindName("ConfirmButton")).Content);
                Assert.Equal(c.Cancel is not null, ((Button)w.FindName("CancelButton")).Visibility == Visibility.Visible);
                Assert.Equal(c.Details is not null, ((Border)w.FindName("DetailsBorder")).Visibility == Visibility.Visible);
                UiHarness.SavePng((FrameworkElement)w.Content, Path.Combine(ScreenshotDir, $"dialog-{++i}-{c.Kind}.png"));
                w.Close();
            }
        });
    }

    [Fact(Timeout = 300_000)]
    public async Task Screenshots_of_every_page_in_both_themes_and_two_widths_are_written()
    {
        await fx.RunAsync(async () =>
        {
            using var h = UiHarness.Create();
            h.Vm.Settings.ThemeChanged += WpfApp.ApplyTheme;
            // one installed patch so "installed" and "backups" show real content
            var entry = h.Svc.Library.List().First(e => e.Manifest.Id == "fa-test");
            await h.Svc.InstallAsync(entry, null, null, CancellationToken.None);

            var written = 0;
            try
            {
                foreach (var theme in new[] { "dark", "light" })
                {
                    WpfApp.ApplyTheme(theme);
                    foreach (var width in new[] { 1180, 900 })
                    {
                        h.Window.Width = width;
                        h.Window.UpdateLayout();
                        var index = 0;
                        foreach (var page in h.Vm.Pages)
                        {
                            await h.GoTo(page.Key);
                            await UiHarness.Idle();
                            h.Window.UpdateLayout();
                            var file = Path.Combine(ScreenshotDir, $"{theme}-{width}-{++index:00}-{page.Key}.png");
                            UiHarness.SavePng(h.Window, file);
                            Assert.True(new FileInfo(file).Length > 6_000, $"screenshot looks empty: {file}");
                            written++;
                        }
                        await h.GoTo("games");
                        await h.Vm.Games.OpenGameAsync("sonic-test");
                        await UiHarness.Idle();
                        h.Window.UpdateLayout();
                        var detail = Path.Combine(ScreenshotDir, $"{theme}-{width}-10-game-detail.png");
                        UiHarness.SavePng(h.Window, detail);
                        Assert.True(new FileInfo(detail).Length > 6_000);
                        written++;
                        h.Vm.Games.BackCommand.Execute(null);
                    }
                }
            }
            finally { WpfApp.ApplyTheme("dark"); }
            Assert.Equal(40, written);
        });
    }
}
