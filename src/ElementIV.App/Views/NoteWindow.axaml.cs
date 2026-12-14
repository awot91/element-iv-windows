using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ElementIV.App.Views;

/// <summary>
/// A note that shows for a few seconds where no view is open to show it: next to the tray, or next
/// to the pill. It never takes the focus, and a click sends it away.
/// </summary>
public partial class NoteWindow : Window
{
    public static readonly TimeSpan Stays = TimeSpan.FromSeconds(6);

    private readonly DispatcherTimer _timer = new() { Interval = Stays };
    private Func<PixelSize, PixelPoint>? _where;

    public NoteWindow()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Dismiss();
        PointerPressed += (_, _) => Dismiss();
    }

    /// <param name="where">Given the size of the note in screen pixels, where it goes.</param>
    public void Tell(Notice notice, double scaling, Func<PixelSize, PixelPoint> where)
    {
        DataContext = notice;
        _where = size => where(size);
        Position = where(WindowGeometry.ToPixels(this.WantedSize(), scaling));
        Show();
        _timer.Stop();
        _timer.Start();
    }

    public void Dismiss()
    {
        _timer.Stop();
        Hide();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty && IsVisible && _where is not null)
            Position = _where(WindowGeometry.ToPixels(change.GetNewValue<Size>(), DesktopScaling));
    }
}
