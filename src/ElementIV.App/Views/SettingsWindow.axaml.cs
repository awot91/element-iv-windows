using Avalonia;
using Avalonia.Controls;

namespace ElementIV.App.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        WindowGeometry.KeepOnScreen(this);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        WindowGeometry.KeepOnScreen(this);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty) WindowGeometry.StayOnScreen(this); // it has grown: a mode more in the list
    }
}
