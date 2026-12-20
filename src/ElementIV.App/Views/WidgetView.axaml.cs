using Avalonia.Controls;
using Avalonia.Input;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

public partial class WidgetView : UserControl
{
    public WidgetView()
    {
        InitializeComponent();
        // The wheel turns the volume over the pill. On the card, the dial does it (AmpCard).
        Pill.PointerWheelChanged += (_, e) =>
        {
            if (DataContext is not ShellViewModel { Amp.IsConnected: true } shell) return;
            shell.Amp.Wheel(e.Delta.Y);
            e.Handled = true;
        };
        // "Turned down from" makes way for the bar as soon as the pointer comes to it.
        PillNote.PointerEntered += (_, _) => (DataContext as ShellViewModel)?.Amp.DismissNote.Execute(null);
    }
}
