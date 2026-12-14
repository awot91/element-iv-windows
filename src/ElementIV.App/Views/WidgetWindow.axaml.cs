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
///
/// That corner is where the user put it, and only the user moves it. When what the widget shows
/// does not fit between the corner and the edge of the screen (a notice on a card that just
/// fitted), the window is pushed onto the screen for as long as that lasts, and is back at its
/// corner afterwards. Worked out from wherever the window happened to be, the push would stay.
/// </summary>
public partial class WidgetWindow : Window
{
    private ShellViewModel? _shell;
    private Anchor _anchor;
    private PixelPoint? _corner; // where the corner that stays put is; the window can be pushed away from it for a while
    private PixelPoint? _pillHome;
    private PixelPoint? _asked; // the last place this code put the window, to tell its own moves from the user's
    private PixelSize? _size; // how large the widget was when it was last put somewhere
    private PixelRect? _rest; // where the widget rests and how large it is there: what is remembered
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

    /// <summary>
    /// Where the widget rests and how large it is there, in screen pixels: what is to be remembered.
    /// Not where it is while it is pushed away from its corner, and not how large a notice makes it
    /// for a few seconds: an app that is quit in such a moment comes back as it was before it.
    /// </summary>
    public PixelRect? Rest => _rest;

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
        var left = at is { } where && screen.Bounds.Contains(where)
            ? new PixelRect(where, was ?? size) // a file from before the size was remembered: as if it were what it is now
            : new PixelRect(Placement.NearTray(screen.Bounds, screen.WorkingArea, size), size);
        _anchor = Placement.AnchorOf(left, screen.WorkingArea);
        _corner = Placement.CornerOf(left, _anchor);
        _rest = left; // as it was left, until it rests somewhere else
        _size = size;
        _pillHome = _shell is { IsExpanded: true } ? pillHome : null;
        Place(Placement.Within(Placement.FromCorner(_corner.Value, size, _anchor), size, screen.WorkingArea));
    }

    /// <summary>Back onto a screen, for when a monitor it was on has gone.</summary>
    public void ComeBack()
    {
        if (!IsVisible || Working() is not { } working) return;
        var size = WindowGeometry.ToPixels(ClientSize, DesktopScaling);
        var at = Placement.Within(Position, size, working);
        if (at != Position)
        {
            // It had to move, so this is its place now.
            Place(at);
            _corner = Placement.CornerOf(new PixelRect(at, size), _anchor);
            _rest = new PixelRect(at, size);
        }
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
            // Back to a pill: its place is where the pill was, wherever its card had to go.
            _pillHome = null;
            _corner = Placement.CornerOf(new PixelRect(home, size), _anchor);
        }
        // From the corner, not from where the window is: it may be there only because the last size did not fit.
        _corner ??= Placement.CornerOf(new PixelRect(Position, WindowGeometry.ToPixels(was + around, DesktopScaling)), _anchor);
        var wanted = Placement.FromCorner(_corner.Value, size, _anchor);
        var at = Placement.Within(wanted, size, working);
        Place(at);
        if (at == wanted && _shell is not { Amp.HasNotice: true }) _rest = new PixelRect(at, size);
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
        // The user has dragged it. Where it is now is its place, and decides which way it grows from here on.
        _asked = null;
        var now = new PixelRect(to, WindowGeometry.ToPixels(ClientSize, DesktopScaling));
        if (Working() is { } working) _anchor = Placement.AnchorOf(now, working);
        _corner = Placement.CornerOf(now, _anchor);
        _rest = now;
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
