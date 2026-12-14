using Avalonia;
using Avalonia.Controls;

namespace ElementIV.App.Views;

/// <summary>
/// Windows are placed in screen pixels but laid out in units that grow with the display scaling;
/// this is where the one becomes the other.
/// </summary>
internal static class WindowGeometry
{
    public static PixelSize ToPixels(Size size, double scaling) =>
        new((int)Math.Ceiling(size.Width * scaling), (int)Math.Ceiling(size.Height * scaling));

    /// <summary>
    /// The size a window that fits its content is about to have. Asked of the content, because the
    /// window's own size is only right after it has been shown and laid out.
    /// </summary>
    public static Size WantedSize(this Window window)
    {
        if (window.Content is not Control content) return window.ClientSize;
        var width = window.SizeToContent.HasFlag(SizeToContent.Width) || double.IsNaN(window.Width) ? double.PositiveInfinity : window.Width;
        content.Measure(new Size(width, double.PositiveInfinity));
        return new Size(double.IsInfinity(width) ? content.DesiredSize.Width : width, content.DesiredSize.Height);
    }
}
