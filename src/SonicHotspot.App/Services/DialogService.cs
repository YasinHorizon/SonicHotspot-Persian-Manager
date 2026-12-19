using System.Windows;
using Microsoft.Win32;
using SonicHotspot.App.Views;
using SonicHotspot.Presentation;

namespace SonicHotspot.App.Services;

public sealed class DialogService : IDialogService
{
    // WPF only accepts Owner after the owner window has been shown. During startup,
    // error reporting can run before MainWindow.Show(), so treat an unshown owner as absent.
    static Window? Owner
    {
        get
        {
            var owner = Application.Current?.MainWindow;
            if (owner is null || !owner.IsVisible) return null;

            // IsVisible is the primary guard. Checking the presentation source also avoids
            // attaching modal dialogs to a window whose native HWND is not ready.
            return PresentationSource.FromVisual(owner) is not null ? owner : null;
        }
    }

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, IReadOnlyList<string>? details = null)
    {
        var owner = Owner;
        var w = new DialogWindow(title, message, kind, details, confirmText: "باشه", cancelText: null, danger: false)
        {
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        if (owner is not null) w.Owner = owner;
        w.ShowDialog();
    }

    public bool Confirm(string title, string message, string confirmText = "تأیید", string cancelText = "انصراف",
        bool danger = false, IReadOnlyList<string>? details = null)
    {
        var owner = Owner;
        var w = new DialogWindow(title, message, danger ? MessageKind.Warning : MessageKind.Info, details, confirmText, cancelText, danger)
        {
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        if (owner is not null) w.Owner = owner;
        return w.ShowDialog() == true;
    }

    public string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        var owner = Owner;
        return (owner is null ? dlg.ShowDialog() : dlg.ShowDialog(owner)) == true ? dlg.FolderName : null;
    }

    public string? PickFile(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        var owner = Owner;
        return (owner is null ? dlg.ShowDialog() : dlg.ShowDialog(owner)) == true ? dlg.FileName : null;
    }
}
