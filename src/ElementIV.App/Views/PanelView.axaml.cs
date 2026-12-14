using Avalonia.Controls;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

public partial class PanelView : UserControl
{
    public PanelView()
    {
        InitializeComponent();
        // The wheel turns the volume while the pointer is on the volume block, and only there.
        VolumeBlock.PointerWheelChanged += (_, e) =>
        {
            if (DataContext is not ShellViewModel shell) return;
            shell.Amp.Wheel(e.Delta.Y);
            e.Handled = true;
        };
    }
}
