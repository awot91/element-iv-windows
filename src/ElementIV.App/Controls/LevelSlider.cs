using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace ElementIV.App.Controls;

/// <summary>
/// The pill's level: a thin bar with a thumb to drag. Bright up to what is heard; while the level
/// rises, dim on to where it is heading, where the thumb is already. Past the ceiling the bar is
/// darker, with a stop across it at the ceiling.
/// </summary>
public sealed class LevelSlider : Control, ICustomHitTest
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<LevelSlider, double>(nameof(Fraction));
    public static readonly StyledProperty<double?> HeadingProperty = AvaloniaProperty.Register<LevelSlider, double?>(nameof(Heading));
    public static readonly StyledProperty<double> CeilingProperty = AvaloniaProperty.Register<LevelSlider, double>(nameof(Ceiling), 1);
    public static readonly StyledProperty<bool> IsMutedProperty = AvaloniaProperty.Register<LevelSlider, bool>(nameof(IsMuted));
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<LevelSlider, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> SurroundProperty = AvaloniaProperty.Register<LevelSlider, IBrush?>(nameof(Surround));
    public static readonly StyledProperty<ICommand?> MoveCommandProperty = AvaloniaProperty.Register<LevelSlider, ICommand?>(nameof(MoveCommand));
    public static readonly StyledProperty<ICommand?> MoveEndedCommandProperty = AvaloniaProperty.Register<LevelSlider, ICommand?>(nameof(MoveEndedCommand));

    /// <summary>How far in from each end the thumb's middle stops: its radius.</summary>
    public const double Inset = 10;
    private const double Line = 6;
    private static readonly Color Card = Color.Parse("#1B1B1D");
    private static readonly IBrush Below = Brush.Parse("#343437"), Beyond = Brush.Parse("#232325");

    static LevelSlider() => AffectsRender<LevelSlider>(FractionProperty, HeadingProperty, CeilingProperty, IsMutedProperty, AccentProperty, SurroundProperty);

    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public double? Heading { get => GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    public double Ceiling { get => GetValue(CeilingProperty); set => SetValue(CeilingProperty, value); }
    public bool IsMuted { get => GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public IBrush? Surround { get => GetValue(SurroundProperty); set => SetValue(SurroundProperty, value); }
    /// <summary>Asked with a fraction of the bar, 0 to 1, while the pointer is down on it.</summary>
    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }
    public ICommand? MoveEndedCommand { get => GetValue(MoveEndedCommandProperty); set => SetValue(MoveEndedCommandProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 120 : availableSize.Width, 28);

    /// <summary>The whole height takes a press, not only the thin line that is drawn.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    /// <summary>Where along the bar a fraction is drawn: the thumb never leaves it.</summary>
    public static double XOf(double fraction, double width) => Inset + Math.Max(0, width - 2 * Inset) * Math.Clamp(fraction, 0, 1);

    /// <summary>The fraction a point along the bar stands for.</summary>
    public static double FractionAt(double x, double width) => width <= 2 * Inset ? 0 : Math.Clamp((x - Inset) / (width - 2 * Inset), 0, 1);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var middle = Bounds.Height / 2;
        var accent = Accent ?? Brush.Parse("#FFA62B");
        var fraction = Math.Clamp(Fraction, 0, 1);
        var rising = Heading is { } heading && heading > fraction + 0.001 && !IsMuted ? heading : (double?)null;
        var (level, goal, stop) = (XOf(fraction, width), XOf(rising ?? fraction, width), Ceiling < 0.999 ? XOf(Ceiling, width) : width);

        var bar = new RoundedRect(new Rect(0, middle - Line / 2, width, Line), Line / 2);
        using (context.PushClip(bar))
        {
            var row = (double from, double to, IBrush brush) =>
            {
                if (to > from) context.DrawRectangle(brush, null, new Rect(from, middle - Line / 2, to - from, Line));
            };
            row(0, level, IsMuted ? Dial.MutedFill : accent);
            row(level, goal, Dial.Blend(accent, new SolidColorBrush(Card), 0.36));
            row(goal, stop, Below);
            row(stop, width, Beyond);
        }
        if (Ceiling < 0.999) context.DrawRectangle(Dial.Ink, null, new RoundedRect(new Rect(stop - 1.25, middle - 7, 2.5, 14), 1.25));

        var thumb = new Point(Heading is { } going && !IsMuted ? XOf(going, width) : level, middle);
        context.DrawEllipse(Surround ?? new SolidColorBrush(Card), null, thumb, 11, 11);
        context.DrawEllipse(IsMuted ? Dial.MutedThumb : Dial.Ink, null, thumb, 8, 8);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        Ask(e.GetPosition(this));
        e.Handled = true; // not the start of dragging the widget about
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ReferenceEquals(e.Pointer.Captured, this)) Ask(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(e.Pointer.Captured, this)) return;
        e.Pointer.Capture(null);
        if (MoveEndedCommand is { } ended && ended.CanExecute(null)) ended.Execute(null);
    }

    private void Ask(Point at)
    {
        if (Bounds.Width <= 0 || MoveCommand is not { } move) return;
        var fraction = FractionAt(at.X, Bounds.Width);
        if (move.CanExecute(fraction)) move.Execute(fraction);
    }
}
