using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ElementIV.App.ViewModels;
using ElementIV.App.Views;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// Settings and the mode editor are as tall as what is in them, and modes make Settings taller.
/// On a laptop that is more than the screen has. These tests give the windows the height a short
/// screen would allow them and use what is then out of sight.
/// </summary>
public class TallWindowTests
{
    private static void Press(Window window, string name)
    {
        var button = window.Called(name);
        button.BringIntoView();
        Rig.Settle();
        window.Click(button);
    }

    /// <summary>Whether all of a control is where the window shows it, not scrolled out of sight.</summary>
    private static bool IsInSight(Window window, Control control)
    {
        Rig.Settle();
        var scroller = control.FindAncestorOfType<ScrollViewer>();
        var frame = scroller is null ? new Rect(window.ClientSize) : new Rect(scroller.TranslatePoint(default, window)!.Value, scroller.Bounds.Size);
        var top = control.TranslatePoint(default, window)!.Value;
        return frame.Contains(new Rect(top, control.Bounds.Size));
    }

    [AvaloniaFact]
    public void Both_windows_come_up_no_taller_than_the_screen_they_are_on()
    {
        using var rig = new Rig();
        rig.Shell.View.OpenSettings.Execute(null);
        rig.Shell.EditMode(0);
        foreach (var window in new Window[] { rig.Shell.Settings!, rig.Shell.ModeEditor! })
        {
            Rig.Settle();
            var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary!;
            Assert.Equal(WindowGeometry.TallestOn(screen.WorkingArea, screen.Scaling), window.MaxHeight);
            Assert.True(window.ClientSize.Height <= window.MaxHeight);
        }
    }

    [AvaloniaFact]
    public void Settings_with_more_in_it_than_fits_is_scrolled_and_all_of_it_can_be_used()
    {
        var ten = Enumerable.Range(1, Shell.MaxModes).Select(i => new Mode { Name = "M" + i, Led = Switch.On }).ToList();
        using var rig = new Rig(new Settings { Modes = ten });
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = rig.Shell.Settings!;
        Rig.Settle();

        settings.MaxHeight = 480; // what a short screen leaves
        Rig.Settle();
        Assert.Equal(480, settings.ClientSize.Height);
        var scroller = settings.GetVisualDescendants().OfType<ScrollViewer>().First();
        Assert.True(scroller.Extent.Height > scroller.Viewport.Height + 100, $"{scroller.Extent.Height} to show in {scroller.Viewport.Height}");

        // The last mode's line is far down. Scrolled to, it works like any other.
        var last = settings.Called("Edit M10");
        Assert.False(IsInSight(settings, last));
        Shots.Save(settings, "settings-short");
        Press(settings, "Move M10 up");
        Assert.Equal("M10", rig.Store.Current.Modes[8].Name);
        Press(settings, "Edit M10");
        Assert.Equal("M10", Assert.IsType<ModeEditorViewModel>(rig.Shell.ModeEditor!.DataContext).Title);
    }

    [AvaloniaFact]
    public void Settings_that_grows_at_the_bottom_of_the_screen_moves_up_and_not_sideways()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = rig.Shell.Settings!;
        Rig.Settle();
        var screen = settings.Screens.ScreenFromWindow(settings) ?? settings.Screens.Primary!;
        var working = screen.WorkingArea;
        int Bottom() => settings.Position.Y + WindowGeometry.ToPixels(settings.ClientSize, screen.Scaling).Height;

        // Parked with its last row on the edge of the screen.
        settings.Position = new PixelPoint(working.X + 300, working.Bottom - WindowGeometry.ToPixels(settings.ClientSize, screen.Scaling).Height);
        Rig.Settle();
        var (left, top, height) = (settings.Position.X, settings.Position.Y, settings.ClientSize.Height);
        Assert.Equal(working.Bottom, Bottom());

        for (var i = 1; i <= 4; i++) rig.Shell.SaveMode(null, new Mode { Name = "M" + i, Led = Switch.On });
        Rig.Settle();
        Assert.True(settings.ClientSize.Height > height + 60, $"{settings.ClientSize.Height} after {height}");
        Assert.True(Bottom() <= working.Bottom, $"the window ends at {Bottom()} on a screen that ends at {working.Bottom}");
        Assert.True(settings.Position.Y < top);
        Assert.Equal(left, settings.Position.X);

        // One that has room below is left where it is.
        settings.Position = new PixelPoint(left, working.Y + 10);
        Rig.Settle();
        rig.Shell.SaveMode(null, new Mode { Name = "M5", Led = Switch.On });
        Rig.Settle();
        Assert.Equal(new PixelPoint(left, working.Y + 10), settings.Position);
    }

    [AvaloniaFact]
    public void An_editor_whose_sentence_takes_another_line_at_the_bottom_of_the_screen_moves_up_too()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var window = rig.Shell.ModeEditor!;
        Rig.Settle();
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary!;
        var working = screen.WorkingArea;
        int Bottom() => window.Position.Y + WindowGeometry.ToPixels(window.ClientSize, screen.Scaling).Height;

        window.Position = new PixelPoint(working.X + 300, working.Bottom - WindowGeometry.ToPixels(window.ClientSize, screen.Scaling).Height);
        Rig.Settle();
        var height = window.ClientSize.Height;
        foreach (var pick in new[] { "Output: Headphones", "Input: Optical", "Volume: set a level", "Loudness: On", "Crossfeed: Off", "LED: Off" }) Press(window, pick);
        Assert.True(window.ClientSize.Height > height, "the sentence under the rows has not taken another line"); // or this test shows nothing
        Assert.True(Bottom() <= working.Bottom, $"the window ends at {Bottom()} on a screen that ends at {working.Bottom}");
        Assert.True(IsInSight(window, window.Called("Save")));
    }

    [AvaloniaFact]
    public void In_an_editor_too_tall_for_the_screen_the_rows_scroll_and_Save_stays_in_reach()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var window = rig.Shell.ModeEditor!;
        Rig.Settle();
        var whole = window.ClientSize.Height;

        window.MaxHeight = 400;
        Rig.Settle();
        Assert.Equal(400, window.ClientSize.Height);
        var rows = window.Named<ScrollViewer>("Rows");
        Assert.True(rows.Extent.Height > rows.Viewport.Height + 100, $"{rows.Extent.Height} to show in {rows.Viewport.Height}");

        // Cancel and Save are not among what scrolls: they are under it, at the bottom of the window.
        foreach (var name in new[] { "Cancel", "Save" })
        {
            var button = window.Called(name);
            Assert.True(IsInSight(window, button), name);
            var top = button.TranslatePoint(default, window)!.Value.Y;
            Assert.True(top >= rows.TranslatePoint(default, window)!.Value.Y + rows.Bounds.Height, name);
            Assert.Equal(400 - 20, top + button.Bounds.Height); // with the same margin under them as on a tall screen
        }
        Assert.False(IsInSight(window, window.Called("LED: Off"))); // the last row is out of sight
        Shots.Save(window, "mode-editor-short");
        Press(window, "LED: Off");
        Assert.True(IsInSight(window, window.Called("Save")));
        Press(window, "Save");
        Assert.Equal([new Mode { Led = Switch.Off }], rig.Store.Current.Modes);

        // With room for all of it, nothing scrolls and the window is as tall as before.
        rig.Shell.EditMode();
        window = rig.Shell.ModeEditor!;
        Rig.Settle();
        Assert.Equal(whole, window.ClientSize.Height);
        rows = window.Named<ScrollViewer>("Rows");
        Assert.Equal(rows.Viewport.Height, rows.Extent.Height);
    }
}
