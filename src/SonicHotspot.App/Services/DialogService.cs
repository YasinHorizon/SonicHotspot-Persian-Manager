using System.Windows;
using Microsoft.Win32;
using SonicHotspot.App.Views;
using SonicHotspot.Presentation;

namespace SonicHotspot.App.Services;

public sealed class DialogService : IDialogService
{
    static Window? Owner => Application.Current?.MainWindow;

    public void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, IReadOnlyList<string>? details = null)
    {
        var w = new DialogWindow(title, message, kind, details, confirmText: "باشه", cancelText: null, danger: false) { Owner = Owner };
        w.ShowDialog();
    }

    public bool Confirm(string title, string message, string confirmText = "تأیید", string cancelText = "انصراف",
        bool danger = false, IReadOnlyList<string>? details = null)
    {
        var w = new DialogWindow(title, message, danger ? MessageKind.Warning : MessageKind.Info, details, confirmText, cancelText, danger) { Owner = Owner };
        return w.ShowDialog() == true;
    }

    public string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return (Owner is null ? dlg.ShowDialog() : dlg.ShowDialog(Owner)) == true ? dlg.FolderName : null;
    }

    public string? PickFile(string title, string filter)
    {
        var dlg = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        return (Owner is null ? dlg.ShowDialog() : dlg.ShowDialog(Owner)) == true ? dlg.FileName : null;
    }
}
