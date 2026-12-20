using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace ElementIV.App.Controls;

/// <summary>
/// An icon drawn as a stroke on a 24-unit grid, in the colour of the text around it, so a button
/// that changes its text colour changes its icon with it.
/// </summary>
public sealed class StrokeIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<StrokeIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<StrokeIcon, double>(nameof(Size), 18);

    /// <summary>How heavy the stroke is, in units of the 24-unit grid: heavier for the small ones.</summary>
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<StrokeIcon, double>(nameof(Thickness), 1.7);

    static StrokeIcon()
    {
        AffectsRender<StrokeIcon>(DataProperty, TextElement.ForegroundProperty, ThicknessProperty);
        AffectsMeasure<StrokeIcon>(SizeProperty);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data) return;
        var pen = new Pen(TextElement.GetForeground(this) ?? Brushes.White, Thickness, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / 24, Bounds.Height / 24)))
            context.DrawGeometry(null, pen, data);
    }
}
