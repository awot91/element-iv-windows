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
        var demo = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(25), IdleClose = TimeSpan.Zero };
        var amp = new AmpViewModel(demo, []);
        demo.Start();
        amp.MoveToFraction.Execute(1.0); // the pointer goes down at the top of the bar: 0 dB
        Assert.Equal(0.0, amp.Heading); // the thumb is there at once
        await Task.Delay(120, TestContext.Current.CancellationToken);
        amp.MoveEnded.Execute(null);
        var stoppedAt = demo.State.VolumeDb!.Value;
        Assert.InRange(stoppedAt, -32, -20); // it had 120 ms at a decibel every 25, and is nowhere near the 0 dB it was heading for
        Assert.Null(amp.Heading);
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
        Assert.Null(rig.Shell.Amp.Heading); // there already
        rig.Shell.Amp.MoveToFraction.Execute(0.25); // asked for where it is: the amp has nothing to do, and nothing is on its way
        Assert.Null(rig.Shell.Amp.Heading);
    }

    [AvaloniaFact]
    public void While_the_level_rises_it_says_where_to_and_the_thumb_is_there_already()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromHours(1), IdleClose = TimeSpan.Zero };
        var amp = new AmpViewModel(demo, []);
        demo.Start();
        _ = demo.MoveTo(-20); // the first step is an hour away
        Rig.Settle();
        Assert.Equal((-20.0, true, "rising to −20.0", true), (amp.Heading!.Value, amp.IsRising, amp.Note, amp.IsNoteLit));
        Assert.Equal(0.75, amp.HeadingFraction!.Value, 6);
        Assert.Equal("−32.0", amp.Level); // what is heard
        amp.MoveEnded.Execute(null); // the pointer lets go: the rise ends where it is
        Rig.Settle();
        Assert.Equal((null, false, null), (amp.Heading, amp.IsRising, amp.Note));
    }

    [AvaloniaFact]
    public void Muted_wins_over_rising_in_what_is_said_and_drawn()
    {
        var stub = new StubAmp();
        var amp = new AmpViewModel(stub, []);
        stub.Is(new AmpState { Link = Link.Connected, HeadphonesDb = -32, RisingTo = -20 });
        Assert.Equal((true, "rising to −20.0", true), (amp.IsRising, amp.Note, amp.IsNoteLit));
        stub.Is(new AmpState { Link = Link.Connected, HeadphonesDb = -32, RisingTo = -20, Muted = true });
        Assert.Equal((false, "muted", false), (amp.IsRising, amp.Note, amp.IsNoteLit));
    }

    [AvaloniaFact]
    public void While_the_port_is_open_it_says_connected_and_out_of_reach_it_says_how_old_even_when_muted()
    {
        var clock = new Clock();
        var stub = new StubAmp();
        var amp = new AmpViewModel(stub, [], simulated: false, clock);
        var then = clock.GetUtcNow() - TimeSpan.FromMinutes(5);
        stub.Is(new AmpState { Link = Link.Connected, HeadphonesDb = -30, PortOpen = true, ReadAt = then });
        Assert.Equal("Connected", amp.Status); // talking to it now: no age
        stub.Is(new AmpState { Link = Link.Busy, HeadphonesDb = -30, Muted = true, ReadAt = then });
        Assert.Equal("last updated 5 min ago", amp.Note); // how old it is says more than that it was muted
    }

    [AvaloniaFact]
    public void Muted_and_turned_down_are_said_under_the_level_and_the_pill_says_the_second_in_place_of_its_bar()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Null(amp.Note);
        amp.ToggleMute.Execute(null);
        Assert.Equal(("muted", "−32.0", true), (amp.Note, amp.Level, amp.IsLevelDim)); // the level is kept
        amp.ToggleMute.Execute(null);
        Assert.Null(amp.Note);

        rig.Amp.Select(Output.Speakers);
        Assert.True(amp.ShowsBar);
        rig.Amp.Select(Output.Headphones); // above −40, so turned down before they came on
        Assert.Equal(("turned down from −32.0", "Lowered from −32.0", false), (amp.Note, amp.PillNote, amp.ShowsBar));
        Assert.Null(amp.Notice); // said where the level is, not in a notice of its own
        amp.Turn(-1); // the user has turned to the level: that is the end of it
        Assert.Equal((null, true), (amp.Note, amp.ShowsBar));

        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones); // at −41 they come on as they are
        Assert.Null(amp.PillNote);
        rig.Amp.MoveTo(-30);
        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones);
        amp.DismissNote.Execute(null); // the pointer on it in the pill
        Assert.True(amp.ShowsBar);
    }

    [AvaloniaFact]
    public void The_ring_goes_to_0_dB_and_the_ceiling_is_a_stop_on_it_that_nothing_goes_past()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal((0.0, 1.0, 0.6), (amp.CeilingDb, amp.CeilingFraction, amp.Fraction)); // −32 of −80…0
        rig.Shell.SetLimits(amp.Limits with { HeadphonesCeilingDb = -20 });
        Assert.Equal((-20.0, 0.75, 0.6), (amp.CeilingDb, amp.CeilingFraction, amp.Fraction)); // the ring stays; the stop moves
        amp.MoveToFraction.Execute(1.0); // the pointer at the very end
        Assert.Equal(("−20.0", (double?)null), (amp.Level, amp.Heading)); // and the thumb with it, not past the stop
        for (var i = 0; i < 10; i++) amp.Turn(1);
        Assert.Equal("−20.0", amp.Level);
        Assert.Equal(-20, rig.Store.Current.Limits.HeadphonesCeilingDb); // and it is remembered
    }

    [AvaloniaFact]
    public void The_output_that_is_not_live_shows_its_level_beside_its_switch()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal(("", "−24.0"), (amp.HeadphonesIdle, amp.SpeakersIdle));
        amp.SelectSpeakers.Execute(null);
        Assert.Equal(("−32.0", ""), (amp.HeadphonesIdle, amp.SpeakersIdle));
    }

    [AvaloniaFact]
    public void The_eq_arrows_step_through_the_profiles_and_round_from_the_last_to_the_first()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal("Flat", amp.ProfileName);
        amp.NextProfile.Execute(null);
        Assert.Equal("Profile 2", amp.ProfileName);
        amp.NextProfile.Execute(null);
        amp.NextProfile.Execute(null);
        Assert.Equal("Flat", amp.ProfileName);
        amp.PreviousProfile.Execute(null);
        Assert.Equal("Profile 3", amp.ProfileName);
    }

    [AvaloniaFact]
    public void A_dac_filter_is_picked_from_a_list_of_all_three()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal(["Fast", "Slow", "Min phase"], amp.Filters.Select(filter => filter.Name));
        Assert.Equal([true, false, false], amp.Filters.Select(filter => filter.IsActive));
        amp.Filters[2].Select.Execute(null);
        Assert.Equal((DacFilter.MinimumPhase, "Min phase"), (rig.Amp.State.Filter, amp.FilterName));
        Assert.Equal([false, false, true], amp.Filters.Select(filter => filter.IsActive));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(59, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(59 * 60 + 59, "59 min ago")]
    [InlineData(3600, "1 h ago")]
    [InlineData(47 * 3600, "47 h ago")]
    [InlineData(48 * 3600, "2 days ago")]
    [InlineData(-5, "just now")] // a clock put back
    public void How_long_ago_is_said_the_way_a_person_says_it(int seconds, string said) =>
        Assert.Equal(said, AmpViewModel.Ago(TimeSpan.FromSeconds(seconds)));

    [AvaloniaFact]
    public void Once_the_port_is_given_back_the_header_says_how_long_ago_the_amp_was_read()
    {
        var clock = new Clock();
        var demo = new DemoAmp { Latency = TimeSpan.Zero, IdleClose = TimeSpan.FromMilliseconds(1), Clock = clock };
        var amp = new AmpViewModel(demo, [], simulated: false, clock);
        demo.Start();
        Rig.Settle();
        for (var waited = 0; demo.State.PortOpen && waited < 2000; waited += 5) Thread.Sleep(5);
        Rig.Settle();
        Assert.Equal(("Updated just now", false, true), (amp.Status, amp.IsTalking, amp.IsResting));
        clock.Pass(TimeSpan.FromMinutes(4));
        Assert.Equal("Updated 4 min ago", amp.Status);
        clock.Pass(TimeSpan.FromHours(2));
        Assert.Equal("Updated 2 h ago", amp.Status);
        amp.ToggleLed.Execute(null); // talking to it again
        Assert.Equal(("Connected", true), (amp.Status, amp.IsTalking));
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
    public void An_amp_that_is_out_of_reach_says_why_and_how_old_what_is_shown_is()
    {
        using var rig = new Rig();
        var amp = rig.Shell.Amp;
        Assert.Equal((true, "Simulated amp", true), (amp.IsConnected, amp.Status, amp.IsTalking));
        var pc = amp.Modes.Single(mode => mode.Name == "PC");
        pc.Run.Execute(null);
        rig.Amp.Pretend(Link.NotFound);
        Assert.True(pc.IsActive); // what the amp was set to stays in view, the mode it was set by too
        Assert.Equal((true, "Not found", false), (amp.IsOut, amp.Status, amp.IsTalking));
        Assert.StartsWith("Is it switched on", amp.StatusTip);
        Assert.Equal(("−24.0", "last updated just now", true), (amp.Level, amp.Note, amp.IsLevelDim)); // as it was
        rig.Clock.Pass(TimeSpan.FromMinutes(3));
        Assert.Equal("last updated 3 min ago", amp.Note);
        rig.Amp.Pretend(Link.Busy);
        Assert.Equal("In use by another app", amp.Status);
        Assert.StartsWith("Only one app", amp.StatusTip);
        rig.Amp.Pretend(Link.NoReply);
        Assert.Equal("Not answering", amp.Status);
        Assert.False(amp.ShowsBar);
        amp.Wheel(5);
        rig.Amp.Pretend(Link.Connected);
        Assert.Equal("−24.0", amp.Level); // nothing was sent to an amp that was not there
        Assert.Null(amp.StatusTip);
    }

    [AvaloniaFact]
    public void An_amp_never_read_says_in_a_few_words_what_to_do()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero, IdleClose = TimeSpan.Zero };
        var amp = new AmpViewModel(demo, [], simulated: false);
        demo.Pretend(Link.Busy);
        Assert.Equal("close JDS Labs Core to connect", amp.Note);
        demo.Pretend(Link.NotFound);
        Assert.Equal("switched on and plugged in?", amp.Note);
    }

    [AvaloniaFact]
    public void An_amp_that_is_real_says_connected()
    {
        var demo = new DemoAmp { Latency = TimeSpan.Zero, IdleClose = TimeSpan.Zero };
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
        var gone = new Mode { Name = "Gone", ProfileId = "9" }; // a profile deleted in JDS Labs' app
        for (var i = 0; i < 2; i++) rig.Amp.Run(gone);
        Assert.Equal(2, told);
    }

    [AvaloniaFact]
    public void Modes_sit_five_to_a_row_and_fewer_have_a_row_to_themselves()
    {
        using var rig = new Rig(new Settings { Modes = ScreenTests.TenModes });
        Assert.Equal(5, rig.Shell.Amp.ModeColumns);
        rig.Shell.RemoveMode(0);
        Assert.Equal(5, rig.Shell.Amp.ModeColumns);
        for (var i = 0; i < 6; i++) rig.Shell.RemoveMode(0);
        Assert.Equal(3, rig.Shell.Amp.ModeColumns);
    }
}
