using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ElementIV.App.Controls;

/// <summary>
/// The level as three quarters of a ring, like the knob it stands for: from the lower left, over
/// the top, to the lower right. Dragging along it asks for a level; the ring shows the one the amp
/// has reported, with a small mark where the pointer has asked it to go.
/// </summary>
public sealed class VolumeRing : Control
{
    public const double StartDegrees = 135, SweepDegrees = 270;

    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<VolumeRing, double>(nameof(Fraction));
    public static readonly StyledProperty<double?> TargetProperty = AvaloniaProperty.Register<VolumeRing, double?>(nameof(Target));
    public static readonly StyledProperty<bool> IsMutedProperty = AvaloniaProperty.Register<VolumeRing, bool>(nameof(IsMuted));
    public static readonly StyledProperty<bool> AtCeilingProperty = AvaloniaProperty.Register<VolumeRing, bool>(nameof(AtCeiling));
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<VolumeRing, double>(nameof(Thickness), 12);
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<VolumeRing, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<ICommand?> MoveCommandProperty = AvaloniaProperty.Register<VolumeRing, ICommand?>(nameof(MoveCommand));
    public static readonly StyledProperty<ICommand?> MoveEndedCommandProperty = AvaloniaProperty.Register<VolumeRing, ICommand?>(nameof(MoveEndedCommand));

    static VolumeRing() =>
        AffectsRender<VolumeRing>(FractionProperty, TargetProperty, IsMutedProperty, AtCeilingProperty, ThicknessProperty, AccentProperty);

    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public double? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    public bool IsMuted { get => GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }
    public bool AtCeiling { get => GetValue(AtCeilingProperty); set => SetValue(AtCeilingProperty, value); }
    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    /// <summary>Asked with a fraction of the ring, 0 to 1, while the pointer is down on it.</summary>
    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }
    public ICommand? MoveEndedCommand { get => GetValue(MoveEndedCommandProperty); set => SetValue(MoveEndedCommandProperty, value); }

    private Point Centre => new(Bounds.Width / 2, Bounds.Height / 2);

    private double Radius => Math.Max(1, Math.Min(Bounds.Width, Bounds.Height) / 2 - Thickness / 2 - 10);

    /// <summary>
    /// Where on the ring a point lies, 0 to 1. In the gap at the bottom the nearer end counts.
    /// </summary>
    public static double FractionAt(Point point, Point centre)
    {
        var degrees = Math.Atan2(point.Y - centre.Y, point.X - centre.X) * 180 / Math.PI;
        var along = ((degrees - StartDegrees) % 360 + 360) % 360;
        if (along <= SweepDegrees) return along / SweepDegrees;
        return along < (SweepDegrees + 360) / 2 ? 1 : 0;
    }

    public override void Render(DrawingContext context)
    {
        var fraction = Math.Clamp(Fraction, 0, 1);
        DrawArc(context, 1, LevelBar.Track);
        if (fraction > 0.002) DrawArc(context, fraction, IsMuted ? LevelBar.MutedFill : AtCeiling ? LevelBar.High : Accent ?? LevelBar.Mid);
        if (Target is { } target && Math.Abs(target - fraction) > 0.01)
            context.DrawEllipse(null, new Pen(LevelBar.Mark, 1.5), PointAt(Math.Clamp(target, 0, 1)), 5, 5);
    }

    private Point PointAt(double fraction)
    {
        var radians = (StartDegrees + SweepDegrees * fraction) * Math.PI / 180;
        return new Point(Centre.X + Radius * Math.Cos(radians), Centre.Y + Radius * Math.Sin(radians));
    }

    private void DrawArc(DrawingContext context, double fraction, IBrush brush)
    {
        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(PointAt(0), false);
            figure.ArcTo(PointAt(fraction), new Size(Radius, Radius), 0, SweepDegrees * fraction > 180, SweepDirection.Clockwise);
            figure.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, Thickness, lineCap: PenLineCap.Round), geometry);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        var fromCentre = Math.Sqrt(Math.Pow(at.X - Centre.X, 2) + Math.Pow(at.Y - Centre.Y, 2));
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Math.Abs(fromCentre - Radius) > Thickness + 10) return;
        e.Pointer.Capture(this);
        Ask(at);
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
        if (MoveCommand is not { } move) return;
        var fraction = FractionAt(at, Centre);
        if (move.CanExecute(fraction)) move.Execute(fraction);
    }
}
