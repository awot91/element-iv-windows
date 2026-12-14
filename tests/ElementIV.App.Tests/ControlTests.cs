using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>The controls, used with a pointer the way a person would use them.</summary>
public class ControlTests
{
    [Theory]
    [InlineData(-1, 1, 0)]        // lower left, where the ring starts
    [InlineData(-1, 0, 1 / 6.0)]  // nine o'clock
    [InlineData(0, -1, 0.5)]      // the top is the middle
    [InlineData(1, 0, 5 / 6.0)]   // three o'clock
    [InlineData(1, 1, 1)]         // lower right, where it ends
    [InlineData(-0.2, 1, 0)]      // in the gap at the bottom, the nearer end counts
    [InlineData(0.2, 1, 1)]
    public void A_point_on_the_ring_is_a_share_of_the_way_round(double x, double y, double expected) =>
        Assert.Equal(expected, VolumeRing.FractionAt(new Point(100 + 80 * x, 100 + 80 * y), new Point(100, 100)), 6);

    [AvaloniaFact]
    public void The_buttons_of_the_panel_work_when_clicked()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        panel.Click(panel.Called("Volume up"));
        Assert.Equal(-31, rig.Amp.State.VolumeDb);
        panel.Click(panel.Called("Volume down"));
        panel.Click(panel.Called("Volume down"));
        Assert.Equal(-33, rig.Amp.State.VolumeDb);
        panel.Click(panel.Called("Mute"));
        Assert.True(rig.Amp.State.Muted);
        panel.Click(panel.Called("Unmute")); // the same button, which now says what it will do
        Assert.False(rig.Amp.State.Muted);

        panel.Click(Segment(panel, "Speakers"));
        Assert.Equal(Output.Speakers, rig.Amp.State.Output);
        Assert.True(Segment(panel, "Speakers").IsOn);
        Assert.False(Segment(panel, "Headphones").IsOn);
        panel.Click(Segment(panel, "Optical"));
        panel.Click(Segment(panel, "Slow"));
        panel.Click(Segment(panel, "Crossfeed"));
        panel.Click(Segment(panel, "LED"));
        panel.Click(Segment(panel, "Profile 3"));
        var state = rig.Amp.State;
        Assert.Equal((Input.Optical, DacFilter.Slow, true, false, "3"), (state.Input, state.Filter, state.Crossfeed, state.Led, state.ActiveProfile));
        Assert.True(Segment(panel, "Game").IsOn); // optical and speakers: the amp is now set the way Game sets it

        panel.Click(Segment(panel, "Night"));
        Assert.Equal((Output.Headphones, -45.0), (rig.Amp.State.Output, rig.Amp.State.VolumeDb!.Value));
    }

    [AvaloniaFact]
    public void The_buttons_of_the_widget_work_when_clicked()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        widget.Click(widget.Called("Mute"));
        Assert.True(rig.Amp.State.Muted);
        widget.Click(widget.Called("Output: headphones. Switch to speakers"));
        Assert.Equal(Output.Speakers, rig.Amp.State.Output);
        widget.Click(widget.Called("Expand"));
        Assert.True(rig.Shell.View.IsExpanded);

        widget.Click(widget.Called("Volume up"));
        Assert.Equal(-23, rig.Amp.State.VolumeDb);
        widget.Click(Segment(widget, "Headphones"));
        Assert.Equal(Output.Headphones, rig.Amp.State.Output);
        var filter = widget.GetVisualDescendants().OfType<StateButton>().First(button => ToolTip.GetTip(button) is string tip && tip.StartsWith("DAC filter"));
        widget.Click(filter);
        Assert.Equal(DacFilter.Slow, rig.Amp.State.Filter);
        widget.Click(widget.Called("Collapse"));
        Assert.True(rig.Shell.View.IsPill);
    }

    [AvaloniaFact]
    public void An_eq_profile_is_picked_in_the_widget_by_a_click_in_its_list_which_then_closes()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.View.IsExpanded = true;
        var widget = rig.Shell.Widget!;
        var picker = widget.Named<Button>("ProfileButton");
        Assert.Equal("Flat", rig.Shell.Amp.ProfileName);

        widget.Click(picker);
        Assert.True(picker.Flyout!.IsOpen);
        widget.Click(Row("Profile 2")); // with the pointer, as a person does it
        Assert.Equal("Profile 2", rig.Shell.Amp.ProfileName);
        Assert.False(picker.Flyout.IsOpen);

        widget.Click(picker);
        widget.Click(Row("Profile 3"));
        Assert.Equal("Profile 3", rig.Shell.Amp.ProfileName);
        Assert.False(picker.Flyout.IsOpen);

        StateButton Row(string name)
        {
            Rig.Settle();
            return widget.GetVisualDescendants().OfType<StateButton>().First(button => button.Content as string == name && button.IsEffectivelyVisible);
        }
    }

    [AvaloniaFact]
    public void The_wheel_turns_the_volume_over_the_volume_and_nowhere_else()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        panel.MouseWheel(panel.PointOn(panel.Named<Border>("VolumeBlock")), new Vector(0, 2));
        Assert.Equal(-30, rig.Amp.State.VolumeDb);
        panel.MouseWheel(panel.PointOn(Segment(panel, "Speakers")), new Vector(0, 5));
        Assert.Equal(-30, rig.Amp.State.VolumeDb);

        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        widget.MouseWheel(widget.PointOn(widget.Named<Border>("Pill"), across: 0.4), new Vector(0, -4));
        Assert.Equal(-34, rig.Amp.State.VolumeDb);
    }

    [AvaloniaFact]
    public void Pressing_on_the_bar_asks_for_that_level_and_lets_go_when_released()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        var bar = panel.GetVisualDescendants().OfType<LevelBar>().Single();
        panel.MouseDown(panel.PointOn(bar, across: 0.25), MouseButton.Left);
        Assert.Equal(-60, rig.Amp.State.VolumeDb); // down is at once
        panel.MouseMove(panel.PointOn(bar, across: 0.5));
        Assert.Equal(-40, rig.Amp.State.VolumeDb); // the amp in these tests rises without waiting
        panel.MouseUp(panel.PointOn(bar, across: 0.5), MouseButton.Left);
        panel.MouseMove(panel.PointOn(bar, across: 0.9)); // no longer held: moving over it does nothing
        Assert.Equal(-40, rig.Amp.State.VolumeDb);
    }

    [AvaloniaFact]
    public void Dragging_along_the_ring_turns_the_volume()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.View.ToggleExpanded.Execute(null);
        Rig.Settle();
        var widget = rig.Shell.Widget!;
        var ring = widget.GetVisualDescendants().OfType<VolumeRing>().Single();
        var centre = widget.PointOn(ring);
        var radius = ring.Bounds.Width / 2 - 16; // the middle of the band
        widget.MouseDown(centre + new Vector(-radius, 0), MouseButton.Left); // nine o'clock: a sixth of the way
        Assert.Equal(Volume.AtFraction(1 / 6.0), rig.Amp.State.VolumeDb);
        widget.MouseMove(centre + new Vector(0, -radius)); // twelve: half way
        Assert.Equal(-40, rig.Amp.State.VolumeDb);
        widget.MouseUp(centre + new Vector(0, -radius), MouseButton.Left);

        widget.MouseDown(centre, MouseButton.Left); // the middle of the dial is not the ring
        widget.MouseUp(centre, MouseButton.Left);
        Assert.Equal(-40, rig.Amp.State.VolumeDb);
    }

    [AvaloniaFact]
    public void A_state_button_is_lit_by_what_is_so_and_says_so_to_a_screen_reader()
    {
        var button = new StateButton();
        Assert.DoesNotContain(":on", button.Classes);
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        var toggle = Assert.IsAssignableFrom<IToggleProvider>(peer);
        Assert.Equal(ToggleState.Off, toggle.ToggleState);
        button.IsOn = true;
        Assert.Contains(":on", button.Classes);
        Assert.Equal(ToggleState.On, toggle.ToggleState);
    }

    /// <summary>A segment, chip or tile by the words on it.</summary>
    private static StateButton Segment(Window window, string text) =>
        window.GetVisualDescendants().OfType<StateButton>().First(button => button.IsEffectivelyVisible && TextOf(button).Contains(text));

    private static string TextOf(Control control) =>
        string.Join(" ", control.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));
}
