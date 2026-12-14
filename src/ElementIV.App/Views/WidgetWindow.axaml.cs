using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using ElementIV.App.ViewModels;

namespace ElementIV.App.Views;

/// <summary>
/// View B as a window: always on top, dragged by any part that is not a control, and it stays
/// where it is put. When it changes between pill and card, the corner nearest a corner of the
/// screen stays where it is, so a pill parked at the bottom opens upwards; collapsing puts the
/// pill back exactly where it was unless the card has been moved since.
/// </summary>
public partial class WidgetWindow : Window
{
    private ShellViewModel? _shell;
    private Anchor _anchor;
    private PixelPoint? _pillHome;
    private PixelPoint? _asked; // the last place this code put the window, to tell its own moves from the user's
    private PixelSize? _size; // how large the widget was when it was last put somewhere
    private bool _quitting;

    public WidgetWindow()
    {
        InitializeComponent();
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        };
        PositionChanged += (_, e) => OnMoved(e.Point);
        PointerEntered += (_, _) => _shell?.Amp.Attend();
        View.SizeChanged += (_, e) => OnResized(e.PreviousSize, e.NewSize);
        DataContextChanged += (_, _) =>
        {
            if (_shell is not null) _shell.PropertyChanged -= OnShellChanged;
            _shell = DataContext as ShellViewModel;
            if (_shell is not null) _shell.PropertyChanged += OnShellChanged;
        };
        Closing += (_, e) =>
        {
            // Alt+F4 does what the × does. Windows shutting down, or the app quitting, is not held up.
            if (_quitting || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            _shell?.HideWidget.Execute(null);
        };
    }

    /// <summary>Raised when the widget is somewhere else or in another form: time to remember it.</summary>
    public event Action? Moved;

    /// <summary>Where the pill returns to when the card is collapsed, while that is known.</summary>
    public PixelPoint? PillHome => _pillHome;

    /// <summary>How large the widget was, in screen pixels, where it now is: to be remembered together with that place.</summary>
    public PixelSize? PlacedSize => _size;

    /// <summary>
    /// Puts the widget where it was left, or next to the tray when it has not been anywhere yet.
    /// Right after a start the card is shorter than it was left: what the amp has is not on it
    /// until the amp has been read. So what is put back is the corner that stays put while the
    /// widget changes size, worked out from where and how large it was. With only the top left to
    /// go by, a card in the lower half of the screen would come up a line higher at every start.
    /// </summary>
    public void Restore(PixelPoint? at, PixelSize? was, PixelPoint? pillHome)
    {
        var screen = (at is { } saved ? Screens.ScreenFromPoint(saved) : null) ?? Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return;
        var size = WindowGeometry.ToPixels(this.WantedSize(), screen.Scaling);
        PixelPoint position;
        if (at is { } where && screen.Bounds.Contains(where))
        {
            var left = new PixelRect(where, was ?? size); // a file from before the size was remembered: as if it were what it is now
            _anchor = Placement.AnchorOf(left, screen.WorkingArea);
            position = Placement.Resized(left, size, _anchor, screen.WorkingArea);
        }
        else
        {
            position = Placement.NearTray(screen.Bounds, screen.WorkingArea, size);
            _anchor = Placement.AnchorOf(new PixelRect(position, size), screen.WorkingArea);
        }
        _size = size;
        _pillHome = _shell is { IsExpanded: true } ? pillHome : null;
        Place(position);
    }

    /// <summary>Back onto a screen, for when a monitor it was on has gone.</summary>
    public void ComeBack()
    {
        if (!IsVisible || Working() is not { } working) return;
        Place(Placement.Within(Position, WindowGeometry.ToPixels(ClientSize, DesktopScaling), working));
        Moved?.Invoke();
    }

    public void Quit()
    {
        _quitting = true;
        Close();
    }

    /// <summary>
    /// What the widget shows has changed size: pill to card or back, or a line more or less on the
    /// card. The view says so, once per change. The window's own size is no guide: a window is made
    /// at a size of the system's choosing and gets to the size of its content in steps.
    /// </summary>
    private void OnResized(Size was, Size now)
    {
        if (!IsVisible || was.Width <= 0 || was.Height <= 0 || Working() is not { } working) return;
        var around = new Size(View.Margin.Left + View.Margin.Right, View.Margin.Top + View.Margin.Bottom);
        var size = WindowGeometry.ToPixels(now + around, DesktopScaling);
        _size = size;
        if (_shell is { IsExpanded: false } && _pillHome is { } home)
        {
            _pillHome = null;
            Place(Placement.Within(home, size, working));
        }
        else
        {
            Place(Placement.Resized(new PixelRect(Position, WindowGeometry.ToPixels(was + around, DesktopScaling)), size, _anchor, working));
        }
        Moved?.Invoke();
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.IsExpanded) || _shell is null || !IsVisible) return;
        if (_shell.IsExpanded) _pillHome = Position; // the size has not changed yet: this is still the pill
        Moved?.Invoke();
    }

    private void OnMoved(PixelPoint to)
    {
        if (to == _asked || !IsVisible) return;
        // The user has dragged it. Where it is now decides which way it grows from here on.
        _asked = null;
        if (Working() is { } working) _anchor = Placement.AnchorOf(new PixelRect(to, WindowGeometry.ToPixels(ClientSize, DesktopScaling)), working);
        if (_shell is { IsExpanded: true }) _pillHome = null;
        Moved?.Invoke();
    }

    private void Place(PixelPoint at)
    {
        _asked = at;
        Position = at;
    }

    private PixelRect? Working() => (Screens.ScreenFromPoint(Position) ?? Screens.Primary ?? Screens.All.FirstOrDefault())?.WorkingArea;
}
