using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

public partial class AmpCard : UserControl
{
    public AmpCard()
    {
        InitializeComponent();
        // The wheel turns the volume over the dial, not over the switches and modes around it.
        Dial.PointerWheelChanged += OnWheel;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (DataContext is not AmpViewModel { IsConnected: true } amp) return;
        amp.Wheel(e.Delta.Y);
        e.Handled = true;
    }

    private void OnProfileChosen(object? sender, RoutedEventArgs e) => Pickers.CloseAfterClick(ProfileButton);

    private void OnFilterChosen(object? sender, RoutedEventArgs e) => Pickers.CloseAfterClick(FilterButton);
}
