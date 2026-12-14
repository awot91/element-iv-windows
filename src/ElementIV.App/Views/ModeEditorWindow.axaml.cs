using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ElementIV.App.Views;

/// <summary>The window in which a mode is made or changed. What it shows and does is in its view model.</summary>
public partial class ModeEditorWindow : Window
{
    public ModeEditorWindow()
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
        if (change.Property == ClientSizeProperty) WindowGeometry.StayOnScreen(this); // it has grown: a line more in what the mode is said to do
    }

    private void OnProfileChosen(object? sender, RoutedEventArgs e) => Pickers.CloseAfterClick(ProfilePicker);
}
