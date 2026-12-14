using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ElementIV.App.Controls;

/// <summary>
/// The level as a bar: green, amber and red as it gets loud, grey while muted. Under it a thin line
/// shows where those zones lie. Dragging asks for a level; the bar itself only ever shows the one
/// the amp has reported, with a small mark where the pointer has asked it to go.
/// </summary>
public sealed class LevelBar : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Fraction));
    public static readonly StyledProperty<double?> TargetProperty = AvaloniaProperty.Register<LevelBar, double?>(nameof(Target));
    public static readonly StyledProperty<double> MidFromProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(MidFrom), 0.625);
    public static readonly StyledProperty<double> HighFromProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(HighFrom), 0.875);
    public static readonly StyledProperty<bool> IsMutedProperty = AvaloniaProperty.Register<LevelBar, bool>(nameof(IsMuted));
    public static readonly StyledProperty<bool> IsCompactProperty = AvaloniaProperty.Register<LevelBar, bool>(nameof(IsCompact));
    public static readonly StyledProperty<IBrush?> SurroundProperty = AvaloniaProperty.Register<LevelBar, IBrush?>(nameof(Surround));
    public static readonly StyledProperty<ICommand?> MoveCommandProperty = AvaloniaProperty.Register<LevelBar, ICommand?>(nameof(MoveCommand));
    public static readonly StyledProperty<ICommand?> MoveEndedCommandProperty = AvaloniaProperty.Register<LevelBar, ICommand?>(nameof(MoveEndedCommand));

    internal static readonly IBrush Track = Brush.Parse("#3A3D46");
    internal static readonly IBrush Low = Brush.Parse("#4CC38A"), Mid = Brush.Parse("#F0A53A"), High = Brush.Parse("#E2606A");
    internal static readonly IBrush LowLine = Brush.Parse("#2F7F5C"), MidLine = Brush.Parse("#B3741C"), HighLine = Brush.Parse("#C2434C");
    internal static readonly IBrush MutedFill = Brush.Parse("#6A6D78"), MutedThumb = Brush.Parse("#8D909B"), Thumb = Brush.Parse("#F3F3F5");
    internal static readonly IBrush Mark = Brush.Parse("#A6A9B3");

    private const double ThumbRadius = 9, Line = 6;

    static LevelBar()
    {
        AffectsRender<LevelBar>(FractionProperty, TargetProperty, MidFromProperty, HighFromProperty, IsMutedProperty, IsCompactProperty, SurroundProperty);
        AffectsMeasure<LevelBar>(IsCompactProperty);
    }

    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public double? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    public double MidFrom { get => GetValue(MidFromProperty); set => SetValue(MidFromProperty, value); }
    public double HighFrom { get => GetValue(HighFromProperty); set => SetValue(HighFromProperty, value); }
    public bool IsMuted { get => GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }
    /// <summary>Only the bar, with nothing to take hold of: the pill's.</summary>
    public bool IsCompact { get => GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }
    /// <summary>What the bar lies on; the thumb is ringed in it.</summary>
    public IBrush? Surround { get => GetValue(SurroundProperty); set => SetValue(SurroundProperty, value); }
    /// <summary>Asked with a fraction of the bar, 0 to 1, while the pointer is down on it.</summary>
    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }
    public ICommand? MoveEndedCommand { get => GetValue(MoveEndedCommandProperty); set => SetValue(MoveEndedCommandProperty, value); }

    /// <summary>The colour that says how loud a point of the bar is.</summary>
    public static IBrush ZoneBrush(double fraction, double midFrom, double highFrom) => fraction < midFrom ? Low : fraction < highFrom ? Mid : High;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 120 : availableSize.Width, IsCompact ? Line : 32);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var fraction = Math.Clamp(Fraction, 0, 1);
        var top = IsCompact ? 0 : 12;
        var fill = IsMuted ? MutedFill : ZoneBrush(fraction, MidFrom, HighFrom);
        context.DrawRectangle(Track, null, new RoundedRect(new Rect(0, top, width, Line), Line / 2));
        if (fraction > 0) context.DrawRectangle(fill, null, new RoundedRect(new Rect(0, top, Math.Max(Line, width * fraction), Line), Line / 2));
        if (IsCompact) return;

        var mid = Math.Clamp(MidFrom, 0, 1) * width;
        var high = Math.Clamp(HighFrom, 0, 1) * width;
        context.DrawRectangle(LowLine, null, new Rect(0, 23, mid, 2));
        context.DrawRectangle(MidLine, null, new Rect(mid, 23, Math.Max(0, high - mid), 2));
        context.DrawRectangle(HighLine, null, new Rect(high, 23, Math.Max(0, width - high), 2));

        var centreY = top + Line / 2;
        if (Target is { } target && Math.Abs(target - fraction) > 0.01)
            context.DrawEllipse(null, new Pen(Mark, 1.5), new Point(Math.Clamp(target, 0, 1) * width, centreY), 5, 5);
        var x = Math.Clamp(width * fraction, ThumbRadius, Math.Max(ThumbRadius, width - ThumbRadius));
        context.DrawEllipse(Surround ?? Brushes.Transparent, null, new Point(x, centreY), ThumbRadius, ThumbRadius);
        context.DrawEllipse(IsMuted ? MutedThumb : Thumb, null, new Point(x, centreY), ThumbRadius - 3, ThumbRadius - 3);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (IsCompact || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        Ask(e.GetPosition(this));
        e.Handled = true;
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
        var fraction = Math.Clamp(at.X / Bounds.Width, 0, 1);
        if (move.CanExecute(fraction)) move.Execute(fraction);
    }
}
