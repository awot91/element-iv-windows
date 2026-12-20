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
        Assert.Equal(expected, Dial.FractionAt(new Point(100 + 80 * x, 100 + 80 * y), new Point(100, 100)), 6);

    [Theory]
    [InlineData(84, true)]   // on the ring
    [InlineData(64, true)]   // near enough, inside
    [InlineData(104, true)]  // and outside
    [InlineData(40, false)]  // the number in its middle
    [InlineData(120, false)] // the scale's labels
    public void A_press_takes_hold_of_the_ring_on_it_or_near_it(double distance, bool holds) =>
        Assert.Equal(holds, Dial.Grabs(Dial.Centre + new Vector(0, -distance)));

    [Theory]
    [InlineData(-80, "−80")]
    [InlineData(0, "0")]
    [InlineData(-10, "−10")]
    [InlineData(-12.5, "−13")]
    public void The_scale_has_whole_numbers(double level, string label) => Assert.Equal(label, Dial.Label(level));

    [Theory]
    [InlineData(10, 0)]    // the thumb's middle stops a radius in from each end
    [InlineData(0, 0)]
    [InlineData(110, 0.5)]
    [InlineData(210, 1)]
    [InlineData(300, 1)]
    public void A_point_along_the_bar_is_a_share_of_it_inside_the_thumbs_reach(double x, double fraction) =>
        Assert.Equal(fraction, LevelSlider.FractionAt(x, 220), 6);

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
        panel.Click(Segment(panel, "Crossfeed"));
        panel.Click(Segment(panel, "LED"));
        panel.Click(panel.Called("Next EQ profile"));
        panel.Click(panel.Called("Next EQ profile"));
        panel.Click(panel.Named<Button>("FilterButton"));
        panel.Click(Row(panel, "Slow"));
        var state = rig.Amp.State;
        Assert.Equal((Input.Optical, DacFilter.Slow, true, false, "3"), (state.Input, state.Filter, state.Crossfeed, state.Led, state.ActiveProfile));
        Assert.True(Segment(panel, "Game").IsOn); // optical and speakers: the amp is now set the way Game sets it
        Assert.True(Segment(panel, "Crossfeed").IsOn);
        Assert.Equal("On", TextOf(Segment(panel, "Crossfeed")).Split(' ').Last()); // and says so in words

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
        widget.Click(widget.Called("Previous EQ profile")); // round from the first to the last
        Assert.Equal("3", rig.Amp.State.ActiveProfile);
        widget.Click(widget.Named<Button>("FilterButton"));
        widget.Click(Row(widget, "Min phase"));
        Assert.Equal(DacFilter.MinimumPhase, rig.Amp.State.Filter);
        Assert.False(widget.Named<Button>("FilterButton").Flyout!.IsOpen); // the list closes once something is picked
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
        widget.Click(Row(widget, "Profile 2")); // with the pointer, as a person does it
        Assert.Equal("Profile 2", rig.Shell.Amp.ProfileName);
        Assert.False(picker.Flyout.IsOpen);

        widget.Click(picker);
        widget.Click(Row(widget, "Profile 3"));
        Assert.Equal("Profile 3", rig.Shell.Amp.ProfileName);
        Assert.False(picker.Flyout.IsOpen);
    }

    [AvaloniaFact]
    public void The_wheel_turns_the_volume_over_the_dial_and_the_pill_and_nowhere_else()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        panel.MouseWheel(panel.PointOn(panel.Named<Panel>("Dial")), new Vector(0, 2));
        Assert.Equal(-30, rig.Amp.State.VolumeDb);
        panel.MouseWheel(panel.PointOn(Segment(panel, "Speakers")), new Vector(0, 5));
        Assert.Equal(-30, rig.Amp.State.VolumeDb);

        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        widget.MouseWheel(widget.PointOn(widget.Named<Border>("Pill"), across: 0.4), new Vector(0, -4));
        Assert.Equal(-34, rig.Amp.State.VolumeDb);
    }

    [AvaloniaFact]
    public void Pressing_on_the_pills_bar_asks_for_that_level_and_lets_go_when_released()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        var bar = widget.GetVisualDescendants().OfType<LevelSlider>().Single();
        var position = widget.Position;
        Point Along(double fraction, double down = 0.5) => widget.PointOn(bar, across: LevelSlider.XOf(fraction, bar.Bounds.Width) / bar.Bounds.Width, down);
        widget.MouseDown(Along(0.1, down: 0.1), MouseButton.Left); // a little above the line takes hold of it too
        widget.MouseUp(Along(0.1, down: 0.1), MouseButton.Left);
        Assert.Equal(-72, rig.Amp.State.VolumeDb);
        rig.Amp.MoveTo(-32);
        widget.MouseDown(Along(0.25), MouseButton.Left);
        Assert.Equal(-60, rig.Amp.State.VolumeDb); // down is at once
        widget.MouseMove(Along(0.5));
        Assert.Equal(-40, rig.Amp.State.VolumeDb); // the amp in these tests rises without waiting
        widget.MouseUp(Along(0.5), MouseButton.Left);
        widget.MouseMove(Along(0.9)); // no longer held: moving over it does nothing
        Assert.Equal(-40, rig.Amp.State.VolumeDb);
        Assert.Equal(position, widget.Position); // and the widget was not dragged about by it
    }

    [AvaloniaFact]
    public void Dragging_along_the_ring_turns_the_volume()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.View.ToggleExpanded.Execute(null);
        Rig.Settle();
        var widget = rig.Shell.Widget!;
        var dial = widget.GetVisualDescendants().OfType<Dial>().Single();
        var centre = dial.TranslatePoint(Dial.Centre, widget)!.Value;
        widget.MouseDown(centre + new Vector(-Dial.Radius, 0), MouseButton.Left); // nine o'clock: a sixth of the way
        Assert.Equal(Volume.AtFraction(1 / 6.0), rig.Amp.State.VolumeDb);
        widget.MouseMove(centre + new Vector(0, -Dial.Radius)); // twelve: half way
        Assert.Equal(-40, rig.Amp.State.VolumeDb);
        widget.MouseUp(centre + new Vector(0, -Dial.Radius), MouseButton.Left);

        widget.MouseDown(centre, MouseButton.Left); // the middle of the dial is not the ring
        widget.MouseUp(centre, MouseButton.Left);
        Assert.Equal(-40, rig.Amp.State.VolumeDb);

        // Near the ring takes hold of it too, inside it and outside it, not only on the line drawn.
        foreach (var distance in new[] { Dial.GrabFrom + 2, Dial.GrabTo - 2 })
        {
            widget.MouseDown(centre + new Vector(-distance, 0), MouseButton.Left);
            widget.MouseUp(centre + new Vector(-distance, 0), MouseButton.Left);
            Assert.Equal(Volume.AtFraction(1 / 6.0), rig.Amp.State.VolumeDb);
            rig.Amp.MoveTo(-40);
        }
    }

    [AvaloniaFact]
    public void The_pointer_on_turned_down_brings_the_pills_bar_back()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones);
        var note = widget.Named<TextBlock>("PillNote");
        Assert.Equal("Lowered from −32.0", note.Text);
        widget.MouseMove(widget.PointOn(note));
        Rig.Settle();
        Assert.False(note.IsEffectivelyVisible);
        Assert.True(widget.GetVisualDescendants().OfType<LevelSlider>().Single().IsEffectivelyVisible);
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

    /// <summary>A row of the list that has dropped down, by its words.</summary>
    private static StateButton Row(Window window, string name)
    {
        Rig.Settle();
        var list = window.GetVisualDescendants().OfType<Button>().Select(button => button.Flyout).OfType<Flyout>().First(flyout => flyout.IsOpen);
        return ((Control)list.Content!).GetVisualDescendants().OfType<StateButton>().First(button => button.Content as string == name);
    }

    /// <summary>A segment, chip or tile by the words on it.</summary>
    private static StateButton Segment(Window window, string text) =>
        window.GetVisualDescendants().OfType<StateButton>().First(button => button.IsEffectivelyVisible && TextOf(button).Contains(text));

    private static string TextOf(Control control) =>
        string.Join(" ", control.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text));
}
