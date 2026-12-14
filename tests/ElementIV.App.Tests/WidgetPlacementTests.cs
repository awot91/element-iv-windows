using Avalonia;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>Where the floating widget is, and where it goes when it changes between pill and card.</summary>
public class WidgetPlacementTests
{
    private static Rig At(int x, int y)
    {
        var rig = new Rig(new Settings { WidgetX = x, WidgetY = y });
        rig.Shell.Start();
        Rig.Settle();
        return rig;
    }

    private static void Toggle(Rig rig)
    {
        rig.Shell.View.ToggleExpanded.Execute(null);
        Rig.Settle();
    }

    [AvaloniaFact]
    public void The_first_time_it_appears_by_the_tray()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        Rig.Settle();
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), widget.Rect().BottomRight);
    }

    [AvaloniaFact]
    public void A_pill_at_the_bottom_right_opens_upwards_and_goes_back_where_it_was()
    {
        using var rig = At(1400, 1100);
        var widget = rig.Shell.Widget!;
        var pill = widget.Rect();
        Assert.Equal(new PixelPoint(1400, 1100), pill.Position);

        Toggle(rig);
        var card = widget.Rect();
        Assert.True(card.Height > 4 * pill.Height);
        Assert.Equal(pill.BottomRight, card.BottomRight);

        Toggle(rig);
        Assert.Equal(pill, widget.Rect());
    }

    [AvaloniaFact]
    public void A_pill_at_the_top_left_opens_downwards()
    {
        using var rig = At(40, 30);
        var pill = rig.Shell.Widget!.Rect();
        Toggle(rig);
        Assert.Equal(pill.TopLeft, rig.Shell.Widget!.Rect().TopLeft);
        Toggle(rig);
        Assert.Equal(pill, rig.Shell.Widget!.Rect());
    }

    [AvaloniaFact]
    public void A_pill_near_the_middle_still_goes_back_exactly()
    {
        // Just below the middle the card opens upwards and ends up mostly in the upper half. The way
        // it grows is decided where the pill was put, not again from where the card now is.
        using var rig = At(700, 650);
        var pill = rig.Shell.Widget!.Rect();
        Toggle(rig);
        Assert.Equal(pill.Bottom, rig.Shell.Widget!.Rect().Bottom);
        Toggle(rig);
        Assert.Equal(pill, rig.Shell.Widget!.Rect());
    }

    [AvaloniaFact]
    public void A_card_that_had_to_be_pushed_onto_the_screen_still_gives_the_pill_its_place_back()
    {
        // Just above the middle the card opens downwards. Muted, it has a line more than usual and
        // no longer fits below the pill, so it is pushed up a little.
        using var rig = At(700, 603);
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        rig.Amp.SetMuted(true);
        var pill = widget.Rect();
        Toggle(rig);
        var card = widget.Rect();
        Assert.True(card.Y < pill.Y && card.Bottom == screen.Bottom, $"this test needs a card that does not fit below the pill; it is {card}");
        Toggle(rig);
        Assert.Equal(pill, widget.Rect()); // not where the pushed card's top is
    }

    [AvaloniaFact]
    public void A_card_that_was_moved_collapses_where_it_is_now()
    {
        using var rig = At(1400, 1100);
        var widget = rig.Shell.Widget!;
        Toggle(rig);
        widget.Position = new PixelPoint(100, 60); // dragged to the top left
        Rig.Settle();
        var card = widget.Rect();
        Toggle(rig);
        Assert.Equal(card.TopLeft, widget.Rect().TopLeft);

        Toggle(rig);
        widget.Position = new PixelPoint(1500, 600); // and to the lower right
        Rig.Settle();
        card = widget.Rect();
        Toggle(rig);
        Assert.Equal(card.BottomRight, widget.Rect().BottomRight);
    }

    [AvaloniaFact]
    public void A_card_that_grows_keeps_its_corner_too()
    {
        using var rig = At(1400, 900); // low on the screen, but not at its edge
        var widget = rig.Shell.Widget!;
        var pill = widget.Rect();
        Toggle(rig);
        var card = widget.Rect();
        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones); // turned down first, and the card says so in a line of its own
        Rig.Settle();
        Assert.True(widget.Rect().Height > card.Height);
        Assert.Equal(pill.BottomRight, widget.Rect().BottomRight); // it grew upwards, twice
    }

    [AvaloniaFact]
    public void It_comes_back_where_it_was_left_and_remembers_where_the_pill_belongs()
    {
        using var rig = At(700, 650);
        var pill = rig.Shell.Widget!.Rect();
        Toggle(rig);
        var card = rig.Shell.Widget!.Rect();

        var again = rig.Restarted();
        Assert.Equal(card, again.Widget!.Rect());
        again.View.ToggleExpanded.Execute(null);
        Rig.Settle();
        Assert.Equal(pill, again.Widget!.Rect());
        again.Quit();
    }

    [AvaloniaFact]
    public async Task A_card_comes_back_where_it_was_left_although_it_starts_out_shorter_than_it_was()
    {
        // At the bottom right, open, with everything an amp that is there puts on it.
        using var rig = At(1400, 1100);
        Toggle(rig);
        var left = rig.Shell.Widget!.Rect();
        rig.Shell.Quit();

        // The next start: the card is shown at once, and the amp is only heard from a moment later.
        for (var start = 1; start <= 3; start++)
        {
            var store = new SettingsStore(rig.Store.FilePath);
            store.Load();
            var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero };
            await amp.Pretend(Link.NotFound);
            var shell = new Shell(amp, store, rig.Startup, rig.Clock);
            shell.Start();
            Rig.Settle();
            var early = shell.Widget!.Rect();
            Assert.True(early.Height < left.Height, $"this test needs a card that starts out shorter than it was left; it is {early} after {left}");
            Assert.Equal(left.BottomRight, early.BottomRight); // the corner that stays put is where it was

            await amp.Pretend(Link.Connected);
            Rig.Settle();
            Assert.Equal(left, shell.Widget!.Rect()); // and with the amp there it is as it was left, start after start
            shell.Quit();
            Rig.Settle();
        }
    }

    [AvaloniaFact]
    public async Task A_card_left_at_the_top_starts_out_shorter_and_grows_downwards()
    {
        using var rig = At(40, 30);
        Toggle(rig);
        var left = rig.Shell.Widget!.Rect();
        rig.Shell.Quit();

        var store = new SettingsStore(rig.Store.FilePath);
        store.Load();
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero };
        await amp.Pretend(Link.NotFound);
        var shell = new Shell(amp, store, rig.Startup, rig.Clock);
        shell.Start();
        Rig.Settle();
        Assert.Equal(left.TopLeft, shell.Widget!.Rect().TopLeft);
        await amp.Pretend(Link.Connected);
        Rig.Settle();
        Assert.Equal(left, shell.Widget!.Rect());
        shell.Quit();
    }

    [AvaloniaFact]
    public void A_settings_file_from_before_the_size_was_remembered_puts_the_widget_where_its_corner_was()
    {
        using var rig = At(700, 650); // only the top left is known, as in files written by 0.2
        Assert.Equal(new PixelPoint(700, 650), rig.Shell.Widget!.Rect().Position);
    }

    [AvaloniaFact]
    public void A_widget_left_on_a_screen_that_is_gone_comes_back_by_the_tray()
    {
        using var rig = At(5200, 300); // a second monitor that is no longer there
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), widget.Rect().BottomRight);
    }

    [AvaloniaFact]
    public void A_widget_left_half_off_the_screen_is_brought_in()
    {
        using var rig = At(1800, 1250);
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), widget.Rect().BottomRight);
    }
}

/// <summary>The arithmetic of placing windows, on screens the tests make up.</summary>
public class PlacementTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);
    private static readonly PixelSize Window = new(400, 600);

    [Theory]
    [InlineData(0, 0, 1920, 1032, 1520, 432)]     // taskbar at the bottom, as Windows 11 has it: bottom right
    [InlineData(0, 48, 1920, 1032, 1520, 48)]     // at the top: top right
    [InlineData(64, 0, 1856, 1080, 64, 480)]      // on the left: bottom left
    [InlineData(0, 0, 1856, 1080, 1456, 480)]     // on the right: bottom right, beside it
    [InlineData(0, 0, 1920, 1080, 1520, 480)]     // hidden: the corner of the screen
    public void A_window_at_the_tray_goes_where_the_taskbar_is(int x, int y, int width, int height, int expectedX, int expectedY) =>
        Assert.Equal(new PixelPoint(expectedX, expectedY), Placement.NearTray(Screen, new PixelRect(x, y, width, height), Window));

    [Fact]
    public void A_second_screen_to_the_left_has_negative_coordinates_and_works_the_same()
    {
        var screen = new PixelRect(-1920, 0, 1920, 1080);
        var working = new PixelRect(-1920, 0, 1920, 1032);
        Assert.Equal(new PixelPoint(-400, 432), Placement.NearTray(screen, working, Window));
        Assert.Equal(Anchor.Right | Anchor.Bottom, Placement.AnchorOf(new PixelRect(-500, 900, 376, 72), working));
        Assert.Equal(Anchor.TopLeft, Placement.AnchorOf(new PixelRect(-1900, 20, 376, 72), working));
    }

    [Theory]
    [InlineData(200, 600, 200)]    // it fits where it is: it stays
    [InlineData(300, 800, 232)]    // its last rows would be under the taskbar: up by as much as that takes
    [InlineData(300, 1100, 0)]     // taller than the screen: the top of it is what has to be in reach
    [InlineData(-40, 600, -40)]    // pushed off the top by the user and still all there below: left alone
    public void A_window_that_has_grown_is_moved_up_only_as_far_as_its_bottom_needs(int top, int height, int expected) =>
        Assert.Equal(expected, Placement.HighEnough(top, height, new PixelRect(0, 0, 1920, 1032)));

    [Theory]
    [InlineData(1920, 1032, 1.0, 968)]     // a desktop monitor
    [InlineData(1920, 1032, 1.5, 624)]     // the same number of pixels on a laptop at 150 %
    [InlineData(1366, 728, 1.0, 664)]      // a small laptop
    [InlineData(800, 300, 1.0, 320)]       // however small the screen, enough to scroll in
    public void A_window_as_tall_as_what_is_in_it_stops_at_the_screen_less_its_title_bar(int width, int height, double scaling, double expected) =>
        Assert.Equal(expected, Views.WindowGeometry.TallestOn(new PixelRect(0, 0, width, height), scaling));

    [Theory]
    [InlineData(100, 100, Anchor.TopLeft)]
    [InlineData(1500, 100, Anchor.Right)]
    [InlineData(100, 900, Anchor.Bottom)]
    [InlineData(1500, 900, Anchor.Right | Anchor.Bottom)]
    public void The_anchor_is_the_corner_nearest_a_corner_of_the_screen(int x, int y, Anchor expected) =>
        Assert.Equal(expected, Placement.AnchorOf(new PixelRect(x, y, 376, 72), Screen));

    [Fact]
    public void A_window_that_changes_size_keeps_its_anchored_corner()
    {
        var pill = new PixelRect(1400, 900, 376, 72);
        var card = new PixelSize(376, 640);
        Assert.Equal(new PixelPoint(1400, 332), Placement.Resized(pill, card, Anchor.Right | Anchor.Bottom, Screen));
        Assert.Equal(new PixelPoint(1400, 100), Placement.Resized(new PixelRect(1400, 100, 376, 72), card, Anchor.TopLeft, Screen));
        Assert.Equal(new PixelPoint(1400, 440), Placement.Resized(pill, card, Anchor.TopLeft, Screen)); // would hang off the bottom: brought in
    }

    [Theory]
    [InlineData(-50, -50, 0, 0)]
    [InlineData(1800, 1000, 1520, 480)]
    [InlineData(700, 200, 700, 200)]
    public void A_window_is_kept_wholly_on_the_screen(int x, int y, int expectedX, int expectedY) =>
        Assert.Equal(new PixelPoint(expectedX, expectedY), Placement.Within(new PixelPoint(x, y), Window, Screen));

    [Fact]
    public void A_window_larger_than_the_screen_starts_at_its_top_left() =>
        Assert.Equal(new PixelPoint(0, 0), Placement.Within(new PixelPoint(300, 300), new PixelSize(3000, 2000), Screen));

    [Fact]
    public void A_note_goes_above_a_pill_in_the_lower_half_and_below_one_in_the_upper()
    {
        var note = new PixelSize(356, 100);
        Assert.Equal(new PixelPoint(1420, 800), Placement.Beside(new PixelRect(1400, 900, 376, 72), note, Screen));
        Assert.Equal(new PixelPoint(100, 172), Placement.Beside(new PixelRect(100, 100, 376, 72), note, Screen));
    }
}
