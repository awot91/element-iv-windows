using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

public partial class WidgetView : UserControl
{
    public WidgetView()
    {
        InitializeComponent();
        // The wheel turns the volume over the pill and over the dial, not over the switches below it.
        Pill.PointerWheelChanged += OnWheel;
        Dial.PointerWheelChanged += OnWheel;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not ShellViewModel { Amp.IsConnected: true } shell) return;
        shell.Amp.Wheel(e.Delta.Y);
        e.Handled = true;
    }

    private void OnProfileChosen(object? sender, RoutedEventArgs e) => Pickers.CloseAfterClick(ProfileButton);
}
