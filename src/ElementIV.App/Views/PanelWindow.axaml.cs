using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

/// <summary>
/// View A as a window: it opens at the tray like the flyouts Windows has there, and closes when
/// the user turns to something else.
/// </summary>
public partial class PanelWindow : Window
{
    private bool _quitting;

    public PanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => Shell?.PanelLostFocus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Shell?.ClosePanel.Execute(null);
        };
        Closing += (_, e) =>
        {
            // Alt+F4 closes the panel, not the app. Windows shutting down, or the app quitting, is not held up.
            if (_quitting || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            Shell?.ClosePanel.Execute(null);
        };
    }

    private ShellViewModel? Shell => DataContext as ShellViewModel;

    public void Open()
    {
        Place();
        Show();
        Activate();
    }

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Its height follows what it shows; the corner at the tray is the one that stays put.
        if (change.Property == ClientSizeProperty && IsVisible) Place();
    }

    private void Place()
    {
        if ((Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen) return;
        Position = Placement.NearTray(screen.Bounds, screen.WorkingArea, WindowGeometry.ToPixels(this.WantedSize(), screen.Scaling));
    }
}
