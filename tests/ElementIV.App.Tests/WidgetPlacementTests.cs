using Avalonia;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>Where the floating widget is, and where it goes when it changes between pill and card.</summary>
public class WidgetPlacementTests
{
    /// <summary>With ten modes: a card as tall as it gets, which with a notice on it no longer fits on the screen in places.</summary>
    private static Rig At(int x, int y)
    {
        var rig = new Rig(new Settings { WidgetX = x, WidgetY = y, Modes = ScreenTests.TenModes });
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
        // Just above the middle the card opens downwards. With a notice on it, it is taller than
        // usual and no longer fits below the pill, so it is pushed up a little.
        using var rig = At(700, 603);
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        Notify(rig); // beside the pill for now, and on the card once it opens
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
        Notify(rig); // a line of its own on the card
        Assert.True(widget.Rect().Height > card.Height);
        Assert.Equal(pill.BottomRight, widget.Rect().BottomRight); // it grew upwards, twice
    }

    /// <summary>Something the card says in a block of its own, for a few seconds: here a long one, to make the card a good deal taller.</summary>
    private static void Notify(Rig rig)
    {
        rig.Shell.Amp.Show(new Notice(NoticeKind.Failure, "Something went wrong",
            string.Join("\n", Enumerable.Range(1, 8).Select(line => $"Line {line} of what went wrong."))));
        Rig.Settle();
        Assert.True(rig.Shell.Amp.HasNotice);
    }

    private static void EndNotice(Rig rig)
    {
        rig.Shell.Amp.EndNotice();
        Rig.Settle();
    }

    /// <summary>How tall the pill, the card and the card with a notice on it are, and the screen they are on.</summary>
    private static (int Pill, int Card, int Notified, PixelRect Screen) Heights()
    {
        using var rig = At(40, 30);
        var widget = rig.Shell.Widget!;
        var pill = widget.Rect().Height;
        Toggle(rig);
        var card = widget.Rect().Height;
        Notify(rig);
        return (pill, card, widget.Rect().Height, widget.Screens.Primary!.WorkingArea);
    }

    [AvaloniaFact]
    public void A_card_that_a_notice_pushes_up_onto_the_screen_is_back_in_its_place_when_the_notice_is_gone()
    {
        // Above the middle, where a card opens downwards. The card fits there. With a notice on it, it does not.
        var (_, tall, notified, screen) = Heights();
        using var rig = At(700, screen.Bottom - tall - (notified - tall) / 2);
        var widget = rig.Shell.Widget!;
        var pill = widget.Rect();
        Toggle(rig);
        var card = widget.Rect();
        Assert.Equal(pill.TopLeft, card.TopLeft);

        for (var time = 1; time <= 3; time++)
        {
            Notify(rig);
            var pushed = widget.Rect();
            Assert.True(pushed.Y < card.Y && pushed.Bottom == screen.Bottom, $"this test needs a card that fits and a notice that does not; it is {card}, then {pushed}");
            EndNotice(rig);
            Assert.Equal(card, widget.Rect()); // not where its top was pushed to, and not a little further off each time
        }
        Toggle(rig);
        Assert.Equal(pill, widget.Rect());
    }

    [AvaloniaFact]
    public void A_card_that_a_notice_pushes_down_from_the_top_of_the_screen_is_back_in_its_place_too()
    {
        // Below the middle, where a card opens upwards. Its top is near the top of the screen, and a notice needs more than is left.
        var (small, tall, notified, screen) = Heights();
        using var rig = At(700, screen.Y + tall + (notified - tall) / 2 - small);
        var widget = rig.Shell.Widget!;
        var pill = widget.Rect();
        Toggle(rig);
        var card = widget.Rect();
        Assert.Equal(pill.BottomRight, card.BottomRight);

        for (var time = 1; time <= 3; time++)
        {
            Notify(rig);
            var pushed = widget.Rect();
            Assert.True(pushed.Y == screen.Y && pushed.Bottom > card.Bottom, $"this test needs a card that fits and a notice that does not; it is {card}, then {pushed}");
            EndNotice(rig);
            Assert.Equal(card, widget.Rect());
        }
        Toggle(rig);
        Assert.Equal(pill, widget.Rect());
    }

    [AvaloniaFact]
    public void A_card_that_is_dragged_while_a_notice_has_it_pushed_away_stays_where_it_was_dragged_to()
    {
        var (_, tall, notified, screen) = Heights();
        using var rig = At(700, screen.Bottom - tall - (notified - tall) / 2); // where the card just fits below its pill
        var widget = rig.Shell.Widget!;
        Toggle(rig);
        Notify(rig);
        Assert.Equal(screen.Bottom, widget.Rect().Bottom); // pushed up
        widget.Position = new PixelPoint(100, 60); // dragged, with the notice on it
        Rig.Settle();
        EndNotice(rig);
        Assert.Equal(new PixelPoint(100, 60), widget.Rect().Position); // that is its place now, not the one before
        Assert.Equal(tall, widget.Rect().Height);
    }

    [AvaloniaFact]
    public void An_app_that_is_quit_while_a_notice_has_the_card_pushed_away_comes_back_with_the_card_in_its_place()
    {
        var (_, tall, notified, screen) = Heights();
        using var rig = At(700, screen.Bottom - tall - (notified - tall) / 2); // where the card just fits below its pill
        var widget = rig.Shell.Widget!;
        Toggle(rig);
        var card = widget.Rect();
        Notify(rig);
        Assert.True(widget.Rect().Y < card.Y && widget.Rect().Bottom == screen.Bottom, $"this test needs a notice that pushes the card up; it is {card}, then {widget.Rect()}");

        var again = rig.Restarted();
        Assert.Equal(card, again.Widget!.Rect());
        again.Quit();
    }

    [AvaloniaFact]
    public void An_app_that_is_quit_while_a_notice_is_on_the_card_does_not_take_the_card_for_one_that_belongs_further_down()
    {
        // Above the middle, and with a notice on it the card's own middle is below it. A card remembered
        // as tall as that would seem to hang from the bottom of the screen, and come back lower.
        var (_, tall, notified, screen) = Heights();
        using var rig = At(700, 40);
        var widget = rig.Shell.Widget!;
        var middle = screen.Y + screen.Height / 2;
        Toggle(rig);
        widget.Position = new PixelPoint(700, middle - (tall + notified) / 4);
        Rig.Settle();
        var card = widget.Rect();
        Notify(rig);
        var withNotice = widget.Rect();
        Assert.True(card.Y == withNotice.Y && card.Center.Y < middle && withNotice.Center.Y > middle, $"this test needs a card above the middle that a notice takes below it; it is {card}, then {withNotice}");

        var again = rig.Restarted();
        Assert.Equal(card, again.Widget!.Rect());
        again.Quit();
    }

    [AvaloniaFact]
    public void A_card_that_was_pushed_up_all_along_comes_back_from_its_corner_when_it_fits_again()
    {
        // With a notice on it, the card is taller and does not fit below its pill.
        using var rig = At(700, 603);
        var widget = rig.Shell.Widget!;
        var screen = widget.Screens.Primary!.WorkingArea;
        Notify(rig);
        Toggle(rig);
        Assert.True(widget.Rect().Y < 603 && widget.Rect().Bottom == screen.Bottom, $"this test needs a card that does not fit below the pill; it is {widget.Rect()}");

        var again = rig.Restarted(); // nothing to say: the card fits
        Assert.Equal(new PixelPoint(700, 603), again.Widget!.Rect().Position); // at its corner, not hanging from where the pushed card ended
        again.View.ToggleExpanded.Execute(null);
        Rig.Settle();
        Assert.Equal(new PixelPoint(700, 603), again.Widget!.Rect().Position); // and the pill where it was
        again.Quit();
    }

    [AvaloniaFact]
    public void A_widget_that_was_dragged_comes_back_where_it_was_dragged_to()
    {
        using var rig = At(1400, 1100);
        var widget = rig.Shell.Widget!;
        Toggle(rig);
        widget.Position = new PixelPoint(220, 90);
        Rig.Settle();
        var card = widget.Rect();

        var again = rig.Restarted();
        Assert.Equal(card, again.Widget!.Rect());
        again.Quit();
    }

    /// <summary>A widget on a second monitor that is then unplugged: it is brought onto the screen that is left.</summary>
    private static PixelRect BroughtBack(Rig rig)
    {
        var widget = rig.Shell.Widget!;
        widget.Position = new PixelPoint(5200, 300);
        Rig.Settle();
        widget.ComeBack();
        Rig.Settle();
        var back = widget.Rect();
        Assert.Equal((widget.Screens.Primary!.WorkingArea.Right, 300), (back.Right, back.Y));
        return back;
    }

    [AvaloniaFact]
    public void A_widget_that_had_to_be_brought_back_onto_the_screen_is_remembered_where_it_was_brought_to()
    {
        using var rig = At(700, 300);
        var back = BroughtBack(rig);
        var again = rig.Restarted();
        Assert.Equal(back, again.Widget!.Rect()); // not by the tray, as one that was left on a screen that is gone
        again.Quit();
    }

    [AvaloniaFact]
    public void A_widget_that_had_to_be_brought_back_onto_the_screen_opens_from_where_it_was_brought_to()
    {
        using var rig = At(700, 300);
        var back = BroughtBack(rig);
        Toggle(rig);
        Assert.Equal(back.TopRight, rig.Shell.Widget!.Rect().TopRight);
        Toggle(rig);
        Assert.Equal(back, rig.Shell.Widget!.Rect());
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

    [Fact]
    public void The_corner_that_stays_put_is_where_the_anchored_edges_meet_and_a_window_is_placed_from_it()
    {
        var pill = new PixelRect(1400, 900, 376, 72);
        Assert.Equal(new PixelPoint(1400, 900), Placement.CornerOf(pill, Anchor.TopLeft));
        Assert.Equal(new PixelPoint(1776, 900), Placement.CornerOf(pill, Anchor.Right));
        Assert.Equal(new PixelPoint(1400, 972), Placement.CornerOf(pill, Anchor.Bottom));
        Assert.Equal(new PixelPoint(1776, 972), Placement.CornerOf(pill, Anchor.Right | Anchor.Bottom));

        var card = new PixelSize(376, 640);
        foreach (var anchor in new[] { Anchor.TopLeft, Anchor.Right, Anchor.Bottom, Anchor.Right | Anchor.Bottom })
        {
            var corner = Placement.CornerOf(pill, anchor);
            Assert.Equal(corner, Placement.CornerOf(new PixelRect(Placement.FromCorner(corner, card, anchor), card), anchor)); // of any size, from that corner
        }
        // Where the window would be, not where it can be: that is for whoever asks to decide.
        Assert.Equal(new PixelPoint(1400, -60), Placement.FromCorner(new PixelPoint(1776, 580), card, Anchor.Right | Anchor.Bottom));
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
