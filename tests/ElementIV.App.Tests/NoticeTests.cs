using Avalonia.Headless.XUnit;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>Where the user is told something: in the view that is open, or in a note where none is.</summary>
public class NoticeTests
{
    private static void LowerHeadphonesBeforeSwitch(Rig rig)
    {
        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones);
        Rig.Settle();
    }

    /// <summary>A mode whose EQ profile was deleted in JDS Labs' app: the amp says no.</summary>
    private static void Refuse(Rig rig)
    {
        rig.Amp.Run(new Mode { Name = "Gone", ProfileId = "9" });
        Rig.Settle();
    }

    [AvaloniaFact]
    public void With_only_the_pill_showing_the_note_appears_beside_it()
    {
        using var rig = new Rig(new Settings { WidgetX = 1400, WidgetY = 1100 });
        rig.Shell.Start();
        Refuse(rig);
        var (note, pill) = (rig.Shell.Note!, rig.Shell.Widget!.Rect());
        Assert.True(note.IsVisible);
        Assert.Equal("The amp said no", ((Notice)note.DataContext!).Title);
        Assert.Equal(pill.Y, note.Rect().Bottom); // above a pill that sits low on the screen
        Assert.Equal(pill.Right, note.Rect().Right);
    }

    [AvaloniaFact]
    public void A_pill_high_on_the_screen_has_its_note_below()
    {
        using var rig = new Rig(new Settings { WidgetX = 60, WidgetY = 40 });
        rig.Shell.Start();
        Refuse(rig);
        var pill = rig.Shell.Widget!.Rect();
        Assert.Equal(pill.Bottom, rig.Shell.Note!.Rect().Y);
        Assert.Equal(pill.X, rig.Shell.Note!.Rect().X);
    }

    [AvaloniaFact]
    public void That_headphones_came_on_turned_down_the_pill_says_itself_in_place_of_its_bar()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        LowerHeadphonesBeforeSwitch(rig);
        Assert.Null(rig.Shell.Note);
        Assert.Equal("Lowered from −32.0", rig.Shell.Amp.PillNote);
    }

    [AvaloniaFact]
    public void The_card_and_the_panel_say_it_themselves()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.View.ToggleExpanded.Execute(null);
        Refuse(rig);
        Assert.Null(rig.Shell.Note);
        Assert.Equal("The amp said no", rig.Shell.Amp.Notice!.Title);
        LowerHeadphonesBeforeSwitch(rig);
        Assert.Null(rig.Shell.Note);
        Assert.Equal("turned down from −32.0", rig.Shell.Amp.Note); // under the level

        rig.Shell.View.ToggleExpanded.Execute(null);
        rig.Shell.View.TrayClicked(); // the pill and the panel: the panel says it
        Refuse(rig);
        Assert.Null(rig.Shell.Note);
    }

    [AvaloniaFact]
    public void With_nothing_showing_the_note_appears_by_the_tray()
    {
        using var rig = new Rig(new Settings { WidgetShown = false, ToldAboutTray = true });
        rig.Shell.Start();
        new TrayMenu(rig.Shell, () => { }); // a mode run from the tray's menu is how this happens
        rig.Amp.Select(Output.Speakers);
        rig.Shell.Amp.Modes.Single(mode => mode.Name == "Music").Run.Execute(null);
        Rig.Settle();
        var note = rig.Shell.Note!;
        var screen = note.Screens.Primary!.WorkingArea;
        Assert.True(note.IsVisible);
        Assert.Equal("Switched to headphones", ((Notice)note.DataContext!).Title); // with nothing else to say it, the whole of it
        Assert.Equal(screen.Bottom, note.Rect().Bottom);
        Assert.Equal(screen.Right, note.Rect().Right);
    }

    [AvaloniaFact]
    public void A_click_sends_the_note_away()
    {
        using var rig = new Rig(new Settings { WidgetShown = false, ToldAboutTray = true });
        LowerHeadphonesBeforeSwitch(rig);
        var note = rig.Shell.Note!;
        Avalonia.Headless.HeadlessWindowExtensions.MouseDown(note, new Avalonia.Point(40, 40), Avalonia.Input.MouseButton.Left);
        Assert.False(note.IsVisible);
    }
}
