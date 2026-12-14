using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ElementIV.App.Controls;
using ElementIV.App.ViewModels;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// A mode that is lit can be pressed again: the amp goes back to how it was set before modes
/// were picked. Here through the views, on the simulated amp. The rules themselves are tested
/// against the simulated Element IV in the core's tests.
/// </summary>
public class GoingBackTests
{
    private const string Hint = "Click again to go back to how the amp was set before";

    private static (Input, Output, double?, bool, bool) Setup(Rig rig)
    {
        Rig.Settle();
        var state = rig.Amp.State;
        return (state.Input, state.Output, state.VolumeDb, state.Loudness, state.Led);
    }

    [AvaloniaFact]
    public void A_click_on_a_lit_mode_goes_back_and_the_mode_says_so_before_it_is_clicked()
    {
        using var rig = new Rig(); // headphones on USB at −32
        var desk = Setup(rig);
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        var game = Assert.IsType<StateButton>(panel.Called("Game"));
        Assert.False(game.IsOn);
        Assert.Null(ToolTip.GetTip(game)); // a click sets it: nothing to explain

        panel.Click(game);
        Assert.True(game.IsOn);
        Assert.Equal((Input.Optical, Output.Speakers), (rig.Amp.State.Input, rig.Amp.State.Output));
        Assert.Equal(Hint, ToolTip.GetTip(game));
        Assert.Null(ToolTip.GetTip(panel.Called("Night"))); // not lit: a click on that one sets it

        panel.Click(game);
        Assert.False(game.IsOn);
        Assert.Equal(desk, Setup(rig));
        Assert.Null(ToolTip.GetTip(game));
    }

    [AvaloniaFact]
    public void After_several_modes_a_click_on_the_lit_one_leads_to_the_setup_from_before_all_of_them()
    {
        using var rig = new Rig();
        var desk = Setup(rig);
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        foreach (var name in new[] { "Game", "Movies", "Night" }) panel.Click(panel.Called(name));
        Assert.Equal((Output.Headphones, -45.0, false), (rig.Amp.State.Output, rig.Amp.State.VolumeDb!.Value, rig.Amp.State.Led));
        Assert.Equal([false, false, true], new[] { "Game", "Movies", "Night" }.Select(name => ((StateButton)panel.Called(name)).IsOn));

        panel.Click(panel.Called("Night"));
        Assert.Equal(desk, Setup(rig));
        Assert.DoesNotContain(rig.Shell.Amp.Modes, mode => mode.GoesBack);
    }

    [AvaloniaFact]
    public void The_tray_menu_and_the_widget_do_it_too_and_they_agree()
    {
        using var rig = new Rig();
        var desk = Setup(rig);
        var menu = new TrayMenu(rig.Shell, () => { });
        rig.Shell.Start();
        rig.Shell.View.IsExpanded = true;
        var widget = rig.Shell.Widget!;

        TrayMenuTests.Click(TrayMenuTests.Item(menu, "PC")); // USB and the speakers
        Rig.Settle();
        Assert.True(TrayMenuTests.Item(menu, "PC").IsChecked);
        var tile = Assert.IsType<StateButton>(widget.Called("PC"));
        Assert.True(tile.IsOn);
        Assert.Equal(Hint, ToolTip.GetTip(tile));

        widget.Click(tile); // set from the menu, undone from the widget: it is the amp that is on, not a button
        Assert.Equal(desk, Setup(rig));
        Assert.False(TrayMenuTests.Item(menu, "PC").IsChecked);

        widget.Click(tile);
        TrayMenuTests.Click(TrayMenuTests.Item(menu, "PC"));
        Rig.Settle();
        Assert.Equal(desk, Setup(rig));
    }

    [AvaloniaFact]
    public void Of_two_lit_modes_only_the_one_a_click_leads_back_from_says_so()
    {
        // Day and Night differ in their level and in nothing else, so on the headphones both are lit.
        var modes = new[] { new Mode { Name = "Day", Output = Output.Headphones, VolumeDb = -30 }, new Mode { Name = "Night", Output = Output.Headphones, VolumeDb = -50 } };
        using var rig = new Rig(new Settings { Modes = [.. modes] }); // the headphones at −32
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        var (day, night) = ((StateButton)panel.Called("Day"), (StateButton)panel.Called("Night"));
        Assert.True(day.IsOn && night.IsOn); // lit, with nothing set yet and so nothing to go back to
        Assert.Null(ToolTip.GetTip(day));

        panel.Click(day);
        Rig.Settle();
        Assert.Equal(-30, rig.Amp.State.VolumeDb);
        Assert.Equal(Hint, ToolTip.GetTip(day));
        Assert.True(night.IsOn);
        Assert.Null(ToolTip.GetTip(night)); // a click on Night turns it down

        panel.Click(night);
        Rig.Settle();
        Assert.Equal(-50, rig.Amp.State.VolumeDb);
        Assert.Equal(Hint, ToolTip.GetTip(night));
        Assert.Null(ToolTip.GetTip(day));

        panel.Click(night);
        Rig.Settle();
        Assert.Equal(-32, rig.Amp.State.VolumeDb); // Night's level taken back, as far as before the two
        Assert.Null(ToolTip.GetTip(night));
    }

    [AvaloniaFact]
    public void When_the_ceiling_moves_under_a_mode_that_is_only_a_level_nothing_says_it_leads_back_any_more()
    {
        var modes = new[] { new Mode { Name = "Loud", VolumeDb = -10 }, new Mode { Name = "Phones", Output = Output.Headphones } };
        using var rig = new Rig(new Settings { Modes = [.. modes], Limits = new Limits { HeadphonesCeilingDb = -20 } }); // the headphones at −32
        var (loud, phones) = (rig.Shell.Amp.Modes[0], rig.Shell.Amp.Modes[1]);
        loud.Run.Execute(null);
        Rig.Settle();
        Assert.Equal(-20, rig.Amp.State.VolumeDb); // as far as the ceiling lets it
        Assert.True(loud.GoesBack && phones.GoesBack); // Phones is lit and has nothing to set

        rig.Shell.SetLimits(new Limits { HeadphonesCeilingDb = -15 });
        Assert.False(loud.IsActive); // Loud would go on to −15 now: it is no longer in use, and with that nothing leads back
        Assert.False(loud.GoesBack || phones.GoesBack);
        phones.Run.Execute(null);
        Rig.Settle();
        Assert.Equal(-20, rig.Amp.State.VolumeDb); // and a click on Phones did set it: nothing went back
    }

    [AvaloniaFact]
    public void A_mode_that_is_only_a_level_is_lit_at_that_level_and_at_no_other()
    {
        using var rig = new Rig(new Settings { Modes = [new Mode { Name = "Quiet", VolumeDb = -50 }], Limits = new Limits { HeadphonesCeilingDb = -20 } });
        var quiet = rig.Shell.Amp.Modes.Single();
        Assert.False(quiet.IsActive); // at −32 it is not in use, which it used to be said to be at any level

        quiet.Run.Execute(null);
        Rig.Settle();
        Assert.Equal(-50, rig.Amp.State.VolumeDb);
        Assert.True(quiet.IsActive && quiet.GoesBack);
        rig.Shell.Amp.VolumeUp.Execute(null);
        Rig.Settle();
        Assert.False(quiet.IsActive || quiet.GoesBack); // turned by hand

        // A level above the ceiling: in use at the ceiling, and relit when the ceiling moves there.
        rig.Shell.SaveMode(rig.Shell.Modes[0], new Mode { Name = "Loud", VolumeDb = -10 });
        var loud = rig.Shell.Amp.Modes.Single();
        loud.Run.Execute(null);
        Rig.Settle();
        Assert.Equal(-20, rig.Amp.State.VolumeDb);
        Assert.True(loud.IsActive);
        rig.Shell.SetLimits(new Limits { HeadphonesCeilingDb = -15 });
        Assert.False(loud.IsActive); // it would go on to −15 now
    }
}
