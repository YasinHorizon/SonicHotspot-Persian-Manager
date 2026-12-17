namespace SonicHotspot.Presentation;

public enum MessageKind { Info, Success, Warning, Error }

/// <summary>Everything the view-models need from the UI toolkit (implemented by WPF in the app, faked in tests).</summary>
public interface IDialogService
{
    void ShowMessage(string title, string message, MessageKind kind = MessageKind.Info, IReadOnlyList<string>? details = null);

    /// <summary>Modal yes/no question. When <paramref name="danger"/> is true the safe (cancel) button is the default.</summary>
    bool Confirm(string title, string message, string confirmText = "تأیید", string cancelText = "انصراف",
        bool danger = false, IReadOnlyList<string>? details = null);

    string? PickFolder(string title);
    string? PickFile(string title, string filter);
}

public interface IShellService
{
    void OpenFolder(string path);
    void RevealFile(string path);
    /// <summary>Only https URLs are opened.</summary>
    void OpenUrl(string url);
    void CopyText(string text);
}

public interface INavigator
{
    Task NavigateAsync(string pageKey);
}
