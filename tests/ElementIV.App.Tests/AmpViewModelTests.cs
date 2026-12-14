using Avalonia.Headless.XUnit;
using ElementIV.App.ViewModels;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>What both views show and do, without either view.</summary>
public class AmpViewModelTests
{
    [AvaloniaFact]
    public void A_notch_of_the_wheel_is_a_decibel_and_up_is_louder()
    {
        using var rig = new Rig();
        rig.Shell.Amp.Wheel(1);
        Assert.Equal("−31.0", rig.Shell.Amp.Level);
        rig.Shell.Amp.Wheel(-3);
        Assert.Equal("−34.0", rig.Shell.Amp.Level);
    }

    [AvaloniaFact]
    public void A_touchpad_turns_in_small_fractions_which_add_up_to_half_decibels()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        amp.Wheel(0.2);
        amp.Wheel(0.2);
        Assert.Equal("−32.0", amp.Level); // 0.4 dB so far: nothing to send yet
        amp.Wheel(0.2);
        Assert.Equal("−31.5", amp.Level);
        for (var i = 0; i < 10; i++) amp.Wheel(-0.25); // down works the same: 2.5 dB in ten small turns
        Assert.Equal("−34.0", amp.Level);
        for (var i = 0; i < 8; i++) amp.Wheel(0.375); // what is left over after a step counts towards the next: 3 dB, not 2
        Assert.Equal("−31.0", amp.Level);
    }

    [AvaloniaFact]
    public void Turning_the_other_way_starts_from_nothing()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        amp.Wheel(0.4); // not yet half a decibel up
        amp.Wheel(-0.4); // had the 0.4 been kept, this would cancel it; it is 0.4 down instead
        amp.Wheel(-0.2);
        Assert.Equal("−32.5", amp.Level);
    }

    [AvaloniaFact]
    public async Task Letting_go_of_the_bar_stops_a_rise_where_it_is()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(25) };
        var amp = new AmpViewModel(demo, []);
        demo.Start();
        amp.MoveToFraction.Execute(1.0); // the pointer goes down at the top of the bar: 0 dB
        Assert.Equal(1.0, amp.Target);
        await Task.Delay(120, TestContext.Current.CancellationToken);
        amp.MoveEnded.Execute(null);
        var stoppedAt = demo.State.VolumeDb!.Value;
        Assert.InRange(stoppedAt, -32, -20); // it had 120 ms at a decibel every 25, and is nowhere near the 0 dB it was heading for
        Assert.Null(amp.Target);
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.Equal(stoppedAt, demo.State.VolumeDb);
    }

    [AvaloniaFact]
    public void Down_on_the_bar_is_at_once()
    {
        using var rig = new Rig();
        rig.Shell.Amp.MoveToFraction.Execute(0.25); // a quarter of the way from −80 to 0
        Assert.Equal("−60.0", rig.Shell.Amp.Level);
        Assert.Equal(0.25, rig.Shell.Amp.Fraction);
    }

    [AvaloniaFact]
    public void Muted_and_at_the_ceiling_are_said_under_the_bar()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.False(amp.HasLevelHint);
        amp.ToggleMute.Execute(null);
        Assert.True(amp.IsMuted);
        Assert.StartsWith("Muted.", amp.LevelHint);
        Assert.Equal("−32.0", amp.Level); // the level is kept
        amp.ToggleMute.Execute(null);
        Assert.False(amp.HasLevelHint);

        rig.Amp.MoveTo(0);
        Assert.True(amp.AtCeiling);
        Assert.StartsWith("The level stops here.", amp.LevelHint);
    }

    [AvaloniaFact]
    public void The_bar_ends_at_the_ceiling_the_user_has_set()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal(("0", 0.6), (amp.CeilingLabel, amp.Fraction)); // −32 of −80…0
        rig.Shell.SetLimits(amp.Limits with { HeadphonesCeilingDb = -20 });
        Assert.Equal("−20", amp.CeilingLabel);
        Assert.Equal(0.8, amp.Fraction, 6); // −32 of −80…−20
        Assert.Equal(["−80", "−65", "−50", "−35"], amp.ScaleLabels);
        for (var i = 0; i < 40; i++) amp.Turn(1);
        Assert.Equal("−20.0", amp.Level);
        Assert.Equal(-20, rig.Store.Current.Limits.HeadphonesCeilingDb); // and it is remembered
    }

    [AvaloniaFact]
    public void A_mode_is_lit_while_the_amp_is_set_its_way()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        var pc = amp.Modes.Single(mode => mode.Name == "PC"); // USB and speakers
        Assert.DoesNotContain(amp.Modes, mode => mode.IsActive);
        pc.Run.Execute(null);
        Assert.True(pc.IsActive);
        Assert.True(amp.IsSpeakers);
        amp.Turn(-5);
        Assert.True(pc.IsActive); // turning the volume does not leave a mode
        amp.SelectOptical.Execute(null);
        Assert.False(pc.IsActive);
        Assert.True(amp.Modes.Single(mode => mode.Name == "Game").IsActive); // optical and speakers is what Game sets
    }

    [AvaloniaFact]
    public void What_the_amp_refuses_is_said_and_nothing_lights_up()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero };
        var amp = new AmpViewModel(demo, [new Mode { Name = "Gone", ProfileId = "9", Output = Output.Speakers }]);
        demo.Start();
        amp.Modes[0].Run.Execute(null);
        Assert.True(amp.Notice!.IsFailure);
        Assert.Equal("The amp said no", amp.Notice.Title);
        Assert.False(amp.Modes[0].IsActive);
        Assert.True(amp.IsHeadphones); // the output was not switched either
    }

    [AvaloniaFact]
    public void An_amp_that_is_out_of_reach_says_why()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal((true, "Simulated amp"), (amp.IsConnected, amp.Status));
        rig.Amp.Pretend(Link.NotFound);
        Assert.Equal((true, "Element IV not found"), (amp.IsOut, amp.OutTitle));
        rig.Amp.Pretend(Link.Busy);
        Assert.Equal("Another app is using the amp", amp.OutTitle);
        rig.Amp.Pretend(Link.NoReply);
        Assert.Equal("The Element IV is not answering", amp.OutTitle);
        amp.Wheel(5);
        rig.Amp.Pretend(Link.Connected);
        Assert.Equal("−32.0", amp.Level); // nothing was sent to an amp that was not there
    }

    [AvaloniaFact]
    public void An_amp_that_is_real_says_connected()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero };
        var amp = new AmpViewModel(demo, [], simulated: false);
        Assert.Equal("Looking for the amp", amp.Status);
        Assert.False(amp.IsConnected);
        demo.Start();
        Assert.Equal("Connected", amp.Status);
    }

    [AvaloniaFact]
    public void The_same_notice_twice_is_told_twice()
    {
        using var rig = new Rig();
        var told = 0;
        rig.Shell.Amp.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AmpViewModel.Notice) && rig.Shell.Amp.Notice is not null) told++; };
        for (var i = 0; i < 2; i++)
        {
            rig.Amp.Select(Output.Speakers);
            rig.Amp.Nudge(-8); // speakers have no level they must come on at, the headphones do
            rig.Amp.Select(Output.Headphones);
            rig.Amp.MoveTo(-32);
        }
        Assert.Equal(2, told);
    }
}
