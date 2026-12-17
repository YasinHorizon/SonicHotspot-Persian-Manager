using System.Windows;
using System.Windows.Media;
using SonicHotspot.App.Services;
using SonicHotspot.Presentation;

namespace SonicHotspot.App.Views;

public partial class DialogWindow : Window
{
    public DialogWindow(string title, string message, MessageKind kind, IReadOnlyList<string>? details,
        string? confirmText, string? cancelText, bool danger)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;

        (IconText.Text, IconText.Foreground) = kind switch
        {
            MessageKind.Success => ("\uE73E", (Brush)FindResource("SuccessBrush")),
            MessageKind.Warning => ("\uE7BA", (Brush)FindResource("WarnBrush")),
            MessageKind.Error => ("\uEA39", (Brush)FindResource("DangerBrush")),
            _ => ("\uE946", (Brush)FindResource("AccentBrush")),
        };

        if (details is { Count: > 0 })
        {
            DetailsList.ItemsSource = details;
            DetailsBorder.Visibility = Visibility.Visible;
        }

        ConfirmButton.Content = confirmText ?? "باشه";
        if (cancelText is null) CancelButton.Visibility = Visibility.Collapsed;
        else CancelButton.Content = cancelText;

        if (danger)
        {
            ConfirmButton.Style = (Style)FindResource("DangerButton");
            // the safe choice is focused, so an accidental Enter never destroys anything
            Loaded += (_, _) => CancelButton.Focus();
        }
        else
        {
            Loaded += (_, _) => ConfirmButton.Focus();
        }

        SourceInitialized += (_, _) => WindowChrome.ApplyTheme(this, App.IsDarkTheme);
    }

    void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
