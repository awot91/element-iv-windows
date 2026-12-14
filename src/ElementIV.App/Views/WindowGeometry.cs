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

    /// <summary>What a title bar and the frame around a window take, with a little air: the tallest window is the screen less this.</summary>
    private const double Around = 64;

    /// <summary>The tallest a window's inside may be on a screen, in the units it is laid out in.</summary>
    public static double TallestOn(PixelRect workingArea, double scaling) => Math.Max(320, workingArea.Height / scaling - Around);

    /// <summary>
    /// For a window that is as tall as what is in it: never taller than the screen it is on, with
    /// room for its title bar. What does not fit is then scrolled to. Asked before the window is
    /// shown (the main screen) and again once it is (the screen it came up on).
    /// </summary>
    public static void KeepOnScreen(Window window)
    {
        if (ScreenOf(window) is { Scaling: > 0 } screen) window.MaxHeight = TallestOn(screen.WorkingArea, screen.Scaling);
    }

    /// <summary>
    /// For a window that has just grown: such a window grows downwards, and one that started in
    /// the middle of the screen would end up with its last rows under the taskbar. It is moved up
    /// by as much as it takes, and no further than the top of the screen. Nothing else about where
    /// the user has put it is touched.
    /// </summary>
    public static void StayOnScreen(Window window)
    {
        if (!window.IsVisible || window.WindowState != WindowState.Normal || ScreenOf(window) is not { Scaling: > 0 } screen) return;
        var top = Placement.HighEnough(window.Position.Y, ToPixels(window.FrameSize ?? window.ClientSize, screen.Scaling).Height, screen.WorkingArea);
        if (top != window.Position.Y) window.Position = window.Position.WithY(top);
    }

    private static Avalonia.Platform.Screen? ScreenOf(Window window) =>
        (window.IsVisible ? window.Screens.ScreenFromWindow(window) : null) ?? window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
}
