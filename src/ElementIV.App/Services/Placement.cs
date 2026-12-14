using Avalonia;

namespace ElementIV.App;

/// <summary>Which edges of a window stay where they are while it changes size.</summary>
[Flags]
public enum Anchor
{
    TopLeft = 0,
    Right = 1,
    Bottom = 2,
}

/// <summary>
/// Where windows go, in screen pixels. Only arithmetic, so that it can be tested without a screen.
/// </summary>
public static class Placement
{
    /// <summary>
    /// Where a window opens next to the tray: in the corner of the working area the tray is in.
    /// The working area is the screen without the taskbar, so where the two differ is where the
    /// taskbar is. At the bottom or on the right the tray is bottom right, at the top it is top
    /// right, on the left it is bottom left.
    /// </summary>
    public static PixelPoint NearTray(PixelRect screen, PixelRect working, PixelSize window)
    {
        var taskbarLeft = working.X > screen.X;
        var taskbarTop = working.Y > screen.Y;
        return Within(new PixelPoint(taskbarLeft ? working.X : working.Right - window.Width,
                                     taskbarTop ? working.Y : working.Bottom - window.Height), window, working);
    }

    /// <summary>The edges of a window that are nearer to the edges of the screen than their opposites are.</summary>
    public static Anchor AnchorOf(PixelRect window, PixelRect working)
    {
        var anchor = Anchor.TopLeft;
        if (window.X + window.Width / 2.0 > working.X + working.Width / 2.0) anchor |= Anchor.Right;
        if (window.Y + window.Height / 2.0 > working.Y + working.Height / 2.0) anchor |= Anchor.Bottom;
        return anchor;
    }

    /// <summary>The corner of a window that stays put: the one its anchored edges meet in.</summary>
    public static PixelPoint CornerOf(PixelRect window, Anchor anchor) =>
        new(anchor.HasFlag(Anchor.Right) ? window.Right : window.X, anchor.HasFlag(Anchor.Bottom) ? window.Bottom : window.Y);

    /// <summary>Where the top left of a window of this size is when its anchored corner is at <paramref name="corner"/>. That can be off the screen.</summary>
    public static PixelPoint FromCorner(PixelPoint corner, PixelSize window, Anchor anchor) =>
        new(anchor.HasFlag(Anchor.Right) ? corner.X - window.Width : corner.X, anchor.HasFlag(Anchor.Bottom) ? corner.Y - window.Height : corner.Y);

    /// <summary>
    /// Where a window goes when it changes size and its anchored edges are to stay where they were:
    /// a widget at the bottom of the screen grows upwards.
    /// </summary>
    public static PixelPoint Resized(PixelRect was, PixelSize now, Anchor anchor, PixelRect working) =>
        Within(FromCorner(CornerOf(was, anchor), now, anchor), now, working);

    /// <summary>Next to another window: above it when that is in the lower half of the screen, below it otherwise.</summary>
    public static PixelPoint Beside(PixelRect other, PixelSize window, PixelRect working, int gap = 0)
    {
        var anchor = AnchorOf(other, working);
        return Within(new PixelPoint(anchor.HasFlag(Anchor.Right) ? other.Right - window.Width : other.X,
                                     anchor.HasFlag(Anchor.Bottom) ? other.Y - gap - window.Height : other.Bottom + gap), window, working);
    }

    /// <summary>The nearest place that is wholly on the screen. A window larger than the screen starts at its top left.</summary>
    public static PixelPoint Within(PixelPoint at, PixelSize window, PixelRect working) =>
        new(Math.Max(working.X, Math.Min(at.X, working.Right - window.Width)),
            Math.Max(working.Y, Math.Min(at.Y, working.Bottom - window.Height)));

    /// <summary>
    /// Where the top of a window has to be for its bottom to be on the screen: where it is, or
    /// higher, and never above the top of the screen. For a window that has grown downwards.
    /// </summary>
    public static int HighEnough(int top, int height, PixelRect working) =>
        Math.Min(top, Math.Max(working.Y, working.Bottom - height));
}
