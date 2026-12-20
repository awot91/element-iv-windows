using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;

namespace ElementIV.App.Controls;

/// <summary>
/// The level as three quarters of a ring, like the knob it stands for: from the lower left, over
/// the top, to the lower right, with a scale around it and a stop where the ceiling is. The bright
/// arc is what is heard. While the level rises, a dim arc goes on to where it is heading and the
/// thumb is there already. Dragging along the ring asks for a level.
///
/// It is drawn for one size, <see cref="Size"/>, which is the card's width; the ring's middle sits
/// a little above the middle of that box, to leave room below for the buttons under it.
/// </summary>
public sealed class Dial : Control, ICustomHitTest
{
    public const double StartDegrees = 135, SweepDegrees = 270;
    public static readonly Size Size = new(328, 212);
    public static readonly Point Centre = new(164, 118);
    public const double Radius = 84, Band = 10;

    /// <summary>How far from the middle a press takes hold of the ring: on it, or near enough.</summary>
    public const double GrabFrom = 64, GrabTo = 104;

    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<Dial, double>(nameof(Fraction));
    public static readonly StyledProperty<double?> HeadingProperty = AvaloniaProperty.Register<Dial, double?>(nameof(Heading));
    public static readonly StyledProperty<double> CeilingProperty = AvaloniaProperty.Register<Dial, double>(nameof(Ceiling), 1);
    public static readonly StyledProperty<double> ScaleTopDbProperty = AvaloniaProperty.Register<Dial, double>(nameof(ScaleTopDb));
    public static readonly StyledProperty<double> CeilingDbProperty = AvaloniaProperty.Register<Dial, double>(nameof(CeilingDb));
    public static readonly StyledProperty<bool> IsMutedProperty = AvaloniaProperty.Register<Dial, bool>(nameof(IsMuted));
    public static readonly StyledProperty<bool> IsDimmedProperty = AvaloniaProperty.Register<Dial, bool>(nameof(IsDimmed));
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<Dial, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> SurroundProperty = AvaloniaProperty.Register<Dial, IBrush?>(nameof(Surround));
    public static readonly StyledProperty<FontFamily?> LabelFontProperty = AvaloniaProperty.Register<Dial, FontFamily?>(nameof(LabelFont));
    public static readonly StyledProperty<ICommand?> MoveCommandProperty = AvaloniaProperty.Register<Dial, ICommand?>(nameof(MoveCommand));
    public static readonly StyledProperty<ICommand?> MoveEndedCommandProperty = AvaloniaProperty.Register<Dial, ICommand?>(nameof(MoveEndedCommand));

    internal static readonly IBrush Ink = Brush.Parse("#F2F0EA"), Ink3 = Brush.Parse("#8E8C87"), MutedFill = Brush.Parse("#6E6D72"),
        MutedThumb = Brush.Parse("#A5A4A8"), TrackBrush = Brush.Parse("#343437");
    private static readonly IBrush MajorTick = Brush.Parse("#7C7B7F"), MinorTick = Brush.Parse("#5A5A5E"), DotInk = Brush.Parse("#55555A");
    // A geometry belongs to the thread it was made on, so each dial has its own.
    private readonly Geometry _lock = StreamGeometry.Parse("M7,11 h10 a2,2 0 0 1 2,2 v5.5 a2,2 0 0 1 -2,2 h-10 a2,2 0 0 1 -2,-2 v-5.5 a2,2 0 0 1 2,-2 z M8 11V8a4 4 0 0 1 8 0v3");

    static Dial() => AffectsRender<Dial>(FractionProperty, HeadingProperty, CeilingProperty, ScaleTopDbProperty, CeilingDbProperty,
        IsMutedProperty, IsDimmedProperty, AccentProperty, SurroundProperty, LabelFontProperty);

    /// <summary>Where the level is, 0 to 1 of the way round.</summary>
    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    /// <summary>Where it is going while it is on its way; null when it is there.</summary>
    public double? Heading { get => GetValue(HeadingProperty); set => SetValue(HeadingProperty, value); }
    /// <summary>Where the ceiling is, 0 to 1 of the way round. Beyond it the ring is dotted.</summary>
    public double Ceiling { get => GetValue(CeilingProperty); set => SetValue(CeilingProperty, value); }
    /// <summary>The level at the end of the ring: 0 dB, or a ceiling above that.</summary>
    public double ScaleTopDb { get => GetValue(ScaleTopDbProperty); set => SetValue(ScaleTopDbProperty, value); }
    public double CeilingDb { get => GetValue(CeilingDbProperty); set => SetValue(CeilingDbProperty, value); }
    public bool IsMuted { get => GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }
    /// <summary>The amp cannot be reached: what is shown is how it was last, and the ring stands back.</summary>
    public bool IsDimmed { get => GetValue(IsDimmedProperty); set => SetValue(IsDimmedProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    /// <summary>What the dial lies on; the thumb is ringed in it.</summary>
    public IBrush? Surround { get => GetValue(SurroundProperty); set => SetValue(SurroundProperty, value); }
    public FontFamily? LabelFont { get => GetValue(LabelFontProperty); set => SetValue(LabelFontProperty, value); }
    /// <summary>Asked with a fraction of the ring, 0 to 1, while the pointer is down on it.</summary>
    public ICommand? MoveCommand { get => GetValue(MoveCommandProperty); set => SetValue(MoveCommandProperty, value); }
    public ICommand? MoveEndedCommand { get => GetValue(MoveEndedCommandProperty); set => SetValue(MoveEndedCommandProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => Size;

    /// <summary>Where on the ring a point lies, 0 to 1. In the gap at the bottom the nearer end counts.</summary>
    public static double FractionAt(Point point, Point centre)
    {
        var degrees = Math.Atan2(point.Y - centre.Y, point.X - centre.X) * 180 / Math.PI;
        var along = ((degrees - StartDegrees) % 360 + 360) % 360;
        if (along <= SweepDegrees) return along / SweepDegrees;
        return along < (SweepDegrees + 360) / 2 ? 1 : 0;
    }

    /// <summary>
    /// The pointer is over the dial where a press takes hold of it: anywhere in the band around the
    /// ring, not only on the stroke that is drawn, and not in the middle, where the number is.
    /// </summary>
    public bool HitTest(Point point) => Grabs(point);

    /// <summary>Whether a press there takes hold of the ring: on it or near it, not in its middle and not far off.</summary>
    public static bool Grabs(Point point)
    {
        var distance = Math.Sqrt(Math.Pow(point.X - Centre.X, 2) + Math.Pow(point.Y - Centre.Y, 2));
        return distance >= GrabFrom && distance <= GrabTo;
    }

    public static Point PointAt(double fraction, double radius)
    {
        var radians = (StartDegrees + SweepDegrees * Math.Clamp(fraction, 0, 1)) * Math.PI / 180;
        return new Point(Centre.X + radius * Math.Cos(radians), Centre.Y + radius * Math.Sin(radians));
    }

    /// <summary>How far round a level is on a scale from the floor to <paramref name="top"/>.</summary>
    public static double FractionOf(double level, double top) => Volume.Fraction(level, top);

    public override void Render(DrawingContext context)
    {
        var accent = Accent ?? Brush.Parse("#FFA62B");
        var surround = Surround ?? Brush.Parse("#1B1B1D");
        var fraction = Math.Clamp(Fraction, 0, 1);
        var ceiling = Math.Clamp(Ceiling, 0, 1);
        var top = Math.Max(ScaleTopDb, Volume.FloorDb + 1);
        // Out of reach the ring stands back as a whole: each colour as it looks at 60 % on the card.
        IBrush Tone(IBrush brush) => IsDimmed ? Blend(brush, surround, 0.6) : brush;

        // The scale: a tick every 10 dB, a longer one every 20. The end of the ring has the stop instead.
        var (major, minor) = (new Pen(Tone(MajorTick), 1.4, lineCap: PenLineCap.Round), new Pen(Tone(MinorTick), 1.2, lineCap: PenLineCap.Round));
        for (var level = Volume.FloorDb; level < top - 0.01; level += 10)
        {
            var at = FractionOf(level, top);
            var isMajor = Math.Abs(level % 20) < 0.01;
            context.DrawLine(isMajor ? major : minor, PointAt(at, 93.5), PointAt(at, isMajor ? 99 : 96.5));
        }
        // Past the ceiling, where nothing can be set, the ring is dots 7.5 apart, counted from its start.
        var before = ArcLength(ceiling);
        DrawArc(context, new Pen(Tone(DotInk), 3, new DashStyle([0.1 / 3, 7.4 / 3], before / 3), PenLineCap.Round), ceiling, 1);
        DrawArc(context, new Pen(Tone(TrackBrush), Band, lineCap: PenLineCap.Round), 0, ceiling);
        if (Heading is { } heading && heading > fraction + 0.001 && !IsMuted && !IsDimmed)
            DrawArc(context, new Pen(Blend(accent, surround, 0.36), Band, lineCap: PenLineCap.Round), fraction, Math.Min(heading, 1));
        if (ArcLength(fraction) > 0.6)
            DrawArc(context, new Pen(Tone(IsMuted || IsDimmed ? MutedFill : accent), Band, lineCap: PenLineCap.Round), 0, fraction);

        // The stop: a short bar across the ring, just past the ceiling.
        var stopAt = StartDegrees + SweepDegrees * ceiling + 3.5;
        var stop = new Point(Centre.X + Radius * Math.Cos(stopAt * Math.PI / 180), Centre.Y + Radius * Math.Sin(stopAt * Math.PI / 180));
        using (context.PushTransform(Matrix.CreateRotation((stopAt - 90) * Math.PI / 180) * Matrix.CreateTranslation(stop.X, stop.Y)))
            context.DrawRectangle(Tone(Ink), null, new RoundedRect(new Rect(-1.5, -10, 3, 20), 1.5));

        // The thumb, ringed in the colour of the card, where the level is going or is.
        var thumb = PointAt(Heading is { } going && !IsMuted && !IsDimmed ? going : fraction, Radius);
        context.DrawEllipse(surround, null, thumb, 10, 10);
        context.DrawEllipse(Tone(IsMuted || IsDimmed ? MutedThumb : Ink), null, thumb, 7, 7);

        // The numbers of the scale, and the ceiling's with its lock. Those too close to the ceiling make way for it.
        var typeface = new Typeface(LabelFont ?? FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
        foreach (var level in new double[] { -80, -60, -40, -20, 0 })
        {
            if (level > top + 0.01 || Math.Abs(level - CeilingDb) < 9) continue;
            var text = Text(Label(level), typeface, Ink3);
            var at = PointAt(FractionOf(level, top), 110);
            context.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
        }
        var caption = Text(Label(CeilingDb), typeface, Ink);
        var place = PointAt(FractionOf(CeilingDb + 0.6, top), 114);
        var width = 10 + 3 + caption.Width;
        var left = place.X - width / 2;
        using (context.PushTransform(Matrix.CreateScale(10 / 24.0, 10 / 24.0) * Matrix.CreateTranslation(left, place.Y - 5)))
            context.DrawGeometry(null, new Pen(Ink, 2.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), _lock);
        context.DrawText(caption, new Point(left + 13, place.Y - caption.Height / 2));
    }

    /// <summary>How long the ring is from its start to a fraction of the way round.</summary>
    private static double ArcLength(double fraction) => Math.Clamp(fraction, 0, 1) * SweepDegrees * Math.PI / 180 * Radius;

    /// <summary>A colour laid over another at some strength, as one opaque colour.</summary>
    internal static IBrush Blend(IBrush brush, IBrush under, double amount)
    {
        if (brush is not ISolidColorBrush { Color: var top } || under is not ISolidColorBrush { Color: var bottom }) return brush;
        byte Mix(byte a, byte b) => (byte)Math.Round(a * amount + b * (1 - amount));
        return new SolidColorBrush(Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B)));
    }

    /// <summary>"−80", "0", "+6": a scale has no tenths.</summary>
    public static string Label(double level)
    {
        var whole = Math.Round(level, MidpointRounding.AwayFromZero);
        var text = Math.Abs(whole).ToString("0", CultureInfo.InvariantCulture);
        return whole < 0 ? "−" + text : whole > 0 ? "+" + text : text;
    }

    private static FormattedText Text(string text, Typeface typeface, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11.5, brush);

    private static void DrawArc(DrawingContext context, IPen pen, double from, double to)
    {
        if (to <= from) return;
        var geometry = new StreamGeometry();
        using (var figure = geometry.Open())
        {
            figure.BeginFigure(PointAt(from, Radius), false);
            figure.ArcTo(PointAt(to, Radius), new Size(Radius, Radius), 0, SweepDegrees * (to - from) > 180, SweepDirection.Clockwise);
            figure.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !Grabs(at)) return;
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
