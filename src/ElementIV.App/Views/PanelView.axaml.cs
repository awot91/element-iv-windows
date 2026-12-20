using Avalonia.Controls;

namespace ElementIV.App.Views;

/// <summary>The panel's own part is its header; the rest is <see cref="AmpCard"/>, which also does the wheel.</summary>
public partial class PanelView : UserControl
{
    public PanelView() => InitializeComponent();
}
