using Avalonia;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>The rules for which view shows when, as they were agreed on the design board "Switching between A and B".</summary>
public class SwitchingTests
{
    [AvaloniaFact]
    public void A_click_on_the_tray_icon_opens_the_panel_and_another_closes_it()
    {
        using var rig = new Rig(new Settings { WidgetShown = false });
        rig.Shell.Start();
        Assert.Null(rig.Shell.Panel); // nothing is made before it is needed
        rig.Shell.View.TrayClicked();
        Assert.True(rig.Shell.Panel!.IsVisible);
        rig.Shell.View.TrayClicked();
        Assert.False(rig.Shell.Panel.IsVisible);
    }

    [AvaloniaFact]
    public void The_click_that_takes_the_focus_from_the_panel_does_not_open_it_again()
    {
        using var rig = new Rig();
        var view = rig.Shell.View;
        view.TrayClicked();
        // Pressing the mouse on the taskbar takes the focus, and the panel closes; letting go is what the tray reports as the click.
        view.PanelLostFocus();
        rig.Clock.Pass(120);
        view.TrayClicked();
        Assert.False(view.IsPanelOpen);

        rig.Clock.Pass(600); // a click later on is a click to open it
        view.TrayClicked();
        Assert.True(view.IsPanelOpen);
    }

    [AvaloniaFact]
    public void The_panel_closes_when_the_user_turns_to_something_else_and_at_escape()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        rig.Shell.View.PanelLostFocus();
        Assert.False(panel.IsVisible);

        rig.Clock.Pass(1000);
        rig.Shell.View.TrayClicked();
        Assert.True(panel.IsVisible);
        Avalonia.Headless.HeadlessWindowExtensions.KeyPressQwerty(panel, Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
        Assert.False(panel.IsVisible);
    }

    [AvaloniaFact]
    public void The_tray_icon_opens_the_panel_whether_the_widget_shows_or_not()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        Assert.True(rig.Shell.Widget!.IsVisible);
        rig.Shell.View.TrayClicked();
        Assert.True(rig.Shell.Panel!.IsVisible);
        Assert.True(rig.Shell.Widget.IsVisible); // both at once is fine: they show the same amp
    }

    [AvaloniaFact]
    public void The_panel_opens_in_the_corner_where_the_tray_is()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        Rig.Settle();
        var panel = rig.Shell.Panel!;
        var screen = panel.Screens.Primary!.WorkingArea;
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), panel.Rect().BottomRight);

        var tall = panel.Rect().Height;
        while (rig.Shell.Modes.Count > 0) rig.Shell.RemoveMode(0); // a row less to show: it gets shorter, and stays in its corner
        Rig.Settle();
        Assert.True(panel.Rect().Height < tall);
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), panel.Rect().BottomRight);
    }

    [AvaloniaFact]
    public void Float_brings_the_widget_back_and_the_panel_makes_way()
    {
        using var rig = new Rig(new Settings { WidgetShown = false });
        rig.Shell.Start();
        Assert.Null(rig.Shell.Widget);
        rig.Shell.View.TrayClicked();
        rig.Shell.Panel!.Click(rig.Shell.Panel!.Named<Avalonia.Controls.Button>("FloatButton"));
        Assert.True(rig.Shell.Widget!.IsVisible);
        Assert.False(rig.Shell.Panel!.IsVisible);

        rig.Clock.Pass(1000);
        rig.Shell.View.TrayClicked();
        rig.Shell.Panel!.Click(rig.Shell.Panel!.Named<Avalonia.Controls.Button>("FloatButton")); // and sends it away again
        Assert.False(rig.Shell.Widget.IsVisible);
        Assert.True(rig.Shell.Panel.IsVisible);
    }

    [AvaloniaFact]
    public void Closing_the_widget_hides_it_and_says_once_that_the_app_is_still_running()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        widget.Click(widget.Called("Hide to the tray"));
        Assert.False(widget.IsVisible);
        Assert.False(rig.Store.Current.WidgetShown);
        var note = rig.Shell.Note!;
        Assert.True(note.IsVisible);
        Assert.Equal("Still running", ((Notice)note.DataContext!).Title);
        var screen = note.Screens.Primary!.WorkingArea;
        Assert.Equal(new PixelPoint(screen.Right, screen.Bottom), note.Rect().BottomRight); // where the tray is

        rig.Shell.View.Float.Execute(null);
        Assert.False(note.IsVisible); // the widget is back; the note has nothing left to say
        rig.Shell.View.HideWidget.Execute(null);
        Assert.False(note.IsVisible); // and it is said once only
        Assert.True(rig.Store.Current.ToldAboutTray);
    }

    [AvaloniaFact]
    public void The_widget_cannot_be_closed_for_good_by_the_keyboard()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.Widget!.Close(); // what Alt+F4 does
        Rig.Settle();
        Assert.False(rig.Shell.View.IsWidgetShown);
        rig.Shell.View.Float.Execute(null); // the window is still there to come back
        Assert.True(rig.Shell.Widget.IsVisible);
    }

    [AvaloniaFact]
    public void Starting_the_app_a_second_time_opens_the_panel()
    {
        using var rig = new Rig(new Settings { WidgetShown = false });
        rig.Shell.Start();
        rig.Shell.ComeForward();
        Assert.True(rig.Shell.Panel!.IsVisible);
    }

    [AvaloniaFact]
    public void The_app_starts_the_way_it_was_left()
    {
        using var rig = new Rig(new Settings { WidgetX = 300, WidgetY = 200 });
        rig.Shell.Start();
        rig.Shell.View.ToggleExpanded.Execute(null);
        Rig.Settle();
        var left = rig.Shell.Widget!.Rect();

        var again = rig.Restarted();
        Assert.True(again.View.IsExpanded);
        Assert.Equal(left, again.Widget!.Rect());

        again.View.HideWidget.Execute(null);
        again.Quit();
        var store = new SettingsStore(rig.Store.FilePath);
        store.Load();
        Assert.False(store.Current.WidgetShown); // tray only is a way to leave it, too
        var third = new Shell(new DemoAmp(), store, rig.Startup);
        third.Start();
        Assert.Null(third.Widget);
        third.Quit();
    }
}
