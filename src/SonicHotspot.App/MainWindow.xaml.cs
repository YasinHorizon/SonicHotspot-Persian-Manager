using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using SonicHotspot.App.Services;
using SonicHotspot.Presentation;

namespace SonicHotspot.App;

public partial class MainWindow : Window
{
    MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateCompact();
        SourceInitialized += (_, _) => WindowChrome.ApplyTheme(this, App.IsDarkTheme);
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
            _vm = e.NewValue as MainViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
            UpdateCompact();
        };
    }

    void UpdateCompact()
    {
        if (_vm is not null) _vm.IsCompactNav = ActualWidth < 1020;
    }

    void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || e.AddedItems.Count != 1 || e.AddedItems[0] is not PageViewModel page) return;
        if (!ReferenceEquals(_vm.Current, page)) _vm.NavigateCommand.Execute(page);
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.Current)) return;
        // subtle page transition: fade in + short slide
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
        PageShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }
}
