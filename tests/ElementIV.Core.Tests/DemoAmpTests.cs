using Xunit;

namespace ElementIV.Tests;

/// <summary>The rules any amp behind <see cref="IAmp"/> has to keep, shown on the one that lives in memory.</summary>
public class DemoAmpTests
{
    private static async Task<(DemoAmp Amp, List<AmpState> Seen, List<Notice> Told)> Connected(Limits? limits = null)
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = TimeSpan.Zero, Limits = limits ?? new Limits() };
        var seen = new List<AmpState>();
        var told = new List<Notice>();
        amp.Changed += seen.Add;
        amp.Noticed += told.Add;
        amp.Start();
        Assert.Equal(Link.Connected, amp.State.Link);
        Assert.Equal(-32, amp.State.HeadphonesDb);
        Assert.Equal(-24, amp.State.SpeakersDb);
        await Task.CompletedTask;
        return (amp, seen, told);
    }

    [Fact]
    public async Task Headphones_are_turned_down_before_they_go_live()
    {
        var (amp, seen, told) = await Connected();
        await amp.Select(Output.Speakers);
        Assert.Equal(Output.Speakers, amp.State.Output);
        Assert.Equal(-24, amp.State.VolumeDb); // speakers come on as they were
        Assert.Empty(told);

        seen.Clear();
        await amp.Select(Output.Headphones);
        Assert.Equal(-40, amp.State.VolumeDb);
        Assert.All(seen.Where(s => s.Output == Output.Headphones), s => Assert.Equal(-40, s.HeadphonesDb)); // never heard at −32
        Assert.Equal("Switched to headphones", Assert.Single(told).Title);
        Assert.Contains("−40.0 dB", told[0].Text);
        Assert.Equal(-32, told[0].TurnedDownFrom);
    }

    [Fact]
    public async Task While_the_level_rises_the_state_says_where_it_is_heading()
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(30), IdleClose = TimeSpan.Zero };
        amp.Start();
        var seen = new System.Collections.Concurrent.ConcurrentQueue<AmpState>();
        amp.Changed += seen.Enqueue;
        await amp.MoveTo(-28); // from −32, a decibel at a time
        Assert.Contains(seen, state => state.RisingTo == -28 && state.VolumeDb == -32);
        Assert.Equal((-28.0, (double?)null), (amp.State.VolumeDb!.Value, amp.State.RisingTo));

        var rise = amp.MoveTo(-10);
        while (amp.State.VolumeDb < -26) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.Equal(-10, amp.State.RisingTo);
        await amp.Hold();
        await rise;
        Assert.Null(amp.State.RisingTo);

        seen.Clear();
        await amp.MoveTo(-40); // down: nothing rises on the way
        Assert.DoesNotContain(seen, state => state.RisingTo is not null);
    }

    [Fact]
    public async Task The_port_is_open_while_it_is_used_and_given_back_after_a_moment_and_then_says_when_it_last_answered()
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = TimeSpan.FromMilliseconds(60) };
        var before = DateTimeOffset.UtcNow;
        amp.Start();
        await amp.SetLoudness(false);
        Assert.Equal((true, (DateTimeOffset?)null), (amp.State.PortOpen, amp.State.ReadAt));
        for (var waited = 0; amp.State.PortOpen && waited < 2000; waited += 5) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.False(amp.State.PortOpen);
        Assert.InRange(amp.State.ReadAt!.Value, before, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Headphones_that_are_quiet_enough_are_left_alone()
    {
        var (amp, _, told) = await Connected();
        await amp.Nudge(-20); // −52
        await amp.Select(Output.Speakers);
        await amp.Select(Output.Headphones);
        Assert.Equal(-52, amp.State.VolumeDb);
        Assert.Empty(told);
    }

    [Fact]
    public async Task Nothing_goes_above_the_ceiling()
    {
        var (amp, seen, _) = await Connected(new Limits { HeadphonesCeilingDb = -10 });
        await amp.MoveTo(14);
        Assert.Equal(-10, amp.State.VolumeDb);
        await amp.Nudge(-5);
        for (var i = 0; i < 20; i++) await amp.Nudge(1); // each one arrives before the next: 20 dB asked for
        Assert.Equal(-10, amp.State.VolumeDb);
        await amp.Run(new Mode { Name = "Loud", VolumeDb = 0 });
        Assert.Equal(-10, amp.State.VolumeDb);
        Assert.All(seen, s => Assert.True(s.HeadphonesDb <= -10 || s.HeadphonesDb == -32));
    }

    [Fact]
    public async Task Turns_that_come_while_one_is_under_way_add_up()
    {
        var amp = new DemoAmp { Latency = TimeSpan.FromMilliseconds(15) };
        amp.Start();
        await WaitFor(() => amp.State.Link == Link.Connected);
        var turns = Enumerable.Range(0, 8).Select(_ => amp.Nudge(-1)).ToArray();
        await Task.WhenAll(turns);
        await WaitFor(() => amp.State.VolumeDb == -40);
    }

    [Fact]
    public async Task A_burst_of_upward_turns_cannot_run_away()
    {
        // A wheel that spins freely: 100 notches before the first has been heard.
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(30) };
        amp.Start();
        var seen = new List<double>();
        amp.Changed += state => { lock (seen) seen.Add(state.VolumeDb!.Value); };
        var burst = Enumerable.Range(0, 100).Select(_ => amp.Nudge(1)).ToArray();
        await Task.WhenAll(burst);
        Assert.Equal(-32 + Volume.MaxLeadDb, amp.State.VolumeDb);
        lock (seen) Assert.All(seen.Zip(seen.Skip(1)), pair => Assert.InRange(pair.Second - pair.First, 0, amp.RiseStepDb)); // and at the pace of a rise
    }

    [Fact]
    public async Task Upward_turns_that_arrive_one_by_one_all_count()
    {
        var (amp, _, _) = await Connected();
        for (var i = 0; i < 10; i++) await amp.Nudge(1);
        Assert.Equal(-22, amp.State.VolumeDb);
    }

    [Fact]
    public async Task A_turn_down_ends_a_rise_at_once()
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(40) };
        amp.Start();
        var up = Enumerable.Range(0, 6).Select(_ => amp.Nudge(1)).ToArray(); // heading for −26
        await Task.Delay(60, TestContext.Current.CancellationToken);
        await amp.Nudge(-1);
        await Task.WhenAll(up);
        var level = amp.State.VolumeDb!.Value;
        Assert.InRange(level, -33, -27); // wherever the rise had got to, less one
        await Task.Delay(120, TestContext.Current.CancellationToken);
        Assert.Equal(level, amp.State.VolumeDb); // and it does not start again
        await amp.Nudge(1);
        Assert.Equal(level + 1, amp.State.VolumeDb); // the next turn up counts from here, not from the old target
    }

    [Fact]
    public async Task Looking_again_for_an_amp_that_is_out_finds_what_there_is()
    {
        var (amp, seen, _) = await Connected();
        await amp.Pretend(Link.Busy);
        seen.Clear();
        await amp.Refresh();
        Assert.Equal([Link.Connecting, Link.Busy], seen.Select(s => s.Link));
    }

    [Fact]
    public async Task A_read_says_how_the_amp_is_set_and_looks_again_for_one_that_is_out()
    {
        var (amp, seen, _) = await Connected();
        await amp.Select(Output.Speakers);
        Assert.Equal(Output.Speakers, (await amp.Read()).Output);
        await amp.Pretend(Link.Busy);
        seen.Clear();
        Assert.Equal(Link.Busy, (await amp.Read()).Link);
        Assert.Equal([Link.Connecting, Link.Busy], seen.Select(s => s.Link)); // it looked, as "Look again" does
    }

    [Fact]
    public async Task Mute_keeps_the_level_and_belongs_to_the_output()
    {
        var (amp, _, _) = await Connected();
        await amp.SetMuted(true);
        Assert.True(amp.State.Muted);
        Assert.Equal(-32, amp.State.VolumeDb);
        await amp.Select(Output.Speakers);
        Assert.False(amp.State.Muted);
        await amp.Select(Output.Headphones);
        Assert.True(amp.State.Muted);
        await amp.SetMuted(false);
        Assert.False(amp.State.Muted);
    }

    [Fact]
    public async Task Loudness_and_crossfeed_belong_to_the_output()
    {
        var (amp, _, _) = await Connected();
        Assert.True(amp.State.Loudness);
        await amp.SetCrossfeed(true);
        await amp.Select(Output.Speakers);
        Assert.False(amp.State.Loudness);
        Assert.False(amp.State.Crossfeed);
        await amp.Select(Output.Headphones);
        Assert.True(amp.State.Loudness);
        Assert.True(amp.State.Crossfeed);
    }

    [Fact]
    public async Task A_mode_turns_down_before_the_switch_and_up_after_it()
    {
        var (amp, seen, told) = await Connected();
        await amp.Select(Output.Speakers);
        seen.Clear();

        // Down: headphones are at −32, the mode wants −45. They are at −45 before they are heard.
        await amp.Run(new Mode { Name = "Game", Input = Input.Optical, Output = Output.Headphones, VolumeDb = -45, Loudness = Switch.Off });
        Assert.Equal((Input.Optical, Output.Headphones, -45.0, false), (amp.State.Input, amp.State.Output, amp.State.VolumeDb!.Value, amp.State.Loudness));
        Assert.All(seen.Where(s => s.Output == Output.Headphones), s => Assert.Equal(-45, s.HeadphonesDb));
        Assert.Empty(told); // a mode with a level of its own says nothing about lowering

        // Up: speakers are at −24, the mode wants −12. They are still at −24 when they go live.
        seen.Clear();
        await amp.Run(new Mode { Name = "Movies", Output = Output.Speakers, VolumeDb = -12 });
        Assert.Equal(-24, seen.First(s => s.Output == Output.Speakers).SpeakersDb);
        Assert.Equal(-12, amp.State.VolumeDb);
    }

    [Fact]
    public async Task A_mode_without_a_level_brings_headphones_on_at_their_start_level()
    {
        var (amp, _, told) = await Connected();
        await amp.Select(Output.Speakers);
        await amp.Run(new Mode { Name = "PC", Output = Output.Headphones, Input = Input.Usb });
        Assert.Equal(-40, amp.State.VolumeDb);
        Assert.Single(told);
    }

    [Fact]
    public async Task A_mode_the_amp_refuses_changes_nothing()
    {
        var (amp, _, told) = await Connected();
        var before = amp.State;
        await amp.Run(new Mode { Name = "Gone", Output = Output.Speakers, Input = Input.Optical, ProfileId = "9", VolumeDb = -60 });
        Assert.Equal(before with { HeadphonesDb = before.HeadphonesDb }, amp.State with { SpeakersDb = before.SpeakersDb });
        Assert.Equal((Output.Headphones, Input.Usb, "1"), (amp.State.Output, amp.State.Input, amp.State.ActiveProfile));
        Assert.Equal(NoticeKind.Failure, Assert.Single(told).Kind);

        await amp.Run(new Mode { Name = "Empty" });
        Assert.Equal(2, told.Count);
    }

    [Fact]
    public async Task A_mode_is_in_use_while_the_amp_is_set_its_way_and_the_level_does_not_count()
    {
        var (amp, _, _) = await Connected();
        var night = new Mode { Name = "Night", Output = Output.Speakers, VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off };
        Assert.False(night.Matches(amp.State));
        await amp.Run(night);
        Assert.True(night.Matches(amp.State));
        await amp.Nudge(6);
        Assert.True(night.Matches(amp.State));
        await amp.SetLed(true);
        Assert.False(night.Matches(amp.State));
        Assert.False(new Mode { Name = "Empty" }.Matches(amp.State));
    }

    /// <summary>What a mode could have changed, as the state shows it. Loudness and crossfeed are those of the output that is live.</summary>
    private static string Whole(DemoAmp amp)
    {
        var here = amp.State;
        return $"{here.Output} {here.Input} led {here.Led} profile {here.ActiveProfile} hp {here.HeadphonesDb} sp {here.SpeakersDb} {here.Loudness} {here.Crossfeed}";
    }

    [Fact]
    public async Task A_second_press_of_a_mode_goes_back_to_how_things_were_and_the_headphones_come_back_quietly()
    {
        var (amp, seen, told) = await Connected(); // headphones at −32, on USB
        var desk = Whole(amp);
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On, ProfileId = "2" };
        await amp.Run(game);
        Assert.True(game.Matches(amp.State) && amp.State.CanGoBack);

        seen.Clear();
        await amp.Run(game);
        Assert.Equal(desk, Whole(amp));
        Assert.False(amp.State.CanGoBack);
        var back = seen.Where(state => state.Output == Output.Headphones).ToList();
        Assert.Equal(-40, back[0].HeadphonesDb); // they come on no louder than headphones may come on
        Assert.Equal(-32, back[^1].HeadphonesDb); // and are then turned up to where they were
        await amp.Select(Output.Speakers);
        Assert.False(amp.State.Loudness); // the speakers' loudness is as it was before the mode, too
        Assert.Empty(told); // they ended where they were, so there was nothing to explain
    }

    [Fact]
    public async Task From_mode_to_mode_it_stays_the_setup_from_before_and_a_change_by_hand_starts_afresh()
    {
        var (amp, _, _) = await Connected();
        var desk = Whole(amp);
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var movies = new Mode { Name = "Movies", Input = Input.Optical, Output = Output.Speakers, Led = Switch.Off };
        var music = new Mode { Name = "Music", Output = Output.Headphones, ProfileId = "3", Crossfeed = Switch.On };
        await amp.Run(game);
        await amp.Run(movies);
        await amp.Run(music);
        await amp.Run(music);
        // All of it as before the three, but for the volume: the headphones came on at −40 with
        // Music and are what is being listened to, and a click does not turn that up.
        Assert.Contains("hp -32 ", desk);
        Assert.Equal(desk.Replace("hp -32 ", "hp -40 "), Whole(amp));
        await amp.Nudge(4);
        await amp.Nudge(4);
        Assert.Equal(desk, Whole(amp));

        // By hand in between: that is a setup of the user's own, and where the next press leads back to.
        await amp.Run(game);
        await amp.SetLed(false);
        await amp.Select(Input.Usb);
        Assert.False(amp.State.CanGoBack);
        var own = Whole(amp);
        await amp.Run(movies);
        await amp.Run(movies);
        Assert.Equal(own, Whole(amp));
    }

    [Fact]
    public async Task The_volume_is_turned_up_on_the_way_back_only_as_on_the_real_amp()
    {
        var (amp, _, _) = await Connected(); // headphones at −32
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var music = new Mode { Name = "Music", Output = Output.Headphones, Crossfeed = Switch.On };

        // An output that comes back: up again to where it is set now, when that is quieter than before the modes.
        await amp.Run(game);
        await amp.Run(music);
        await amp.Nudge(-5); // −45
        await amp.Run(game);
        await amp.Run(game);
        Assert.Equal((Output.Headphones, -45.0), (amp.State.Output, amp.State.VolumeDb!.Value));
        // And no louder than before the modes, when it is louder now.
        await amp.Run(game); // remembered from here: −45
        await amp.Run(music);
        await amp.Nudge(4);
        await amp.Nudge(4);
        Assert.Equal(-37, amp.State.VolumeDb);
        await amp.Run(game);
        await amp.Run(game);
        Assert.Equal((Output.Headphones, -45.0), (amp.State.Output, amp.State.VolumeDb!.Value));

        // A level of the mode set last is taken back, as far as the level from before the modes. One of a mode before it is not.
        var loud = new Mode { Name = "Loud", Input = Input.Optical, VolumeDb = -35 };
        var quiet = new Mode { Name = "Quiet", Input = Input.Optical, VolumeDb = -60 };
        await amp.Run(loud);
        Assert.False(quiet.LeadsBack(amp.State, amp.Limits)); // in use along with Loud, with its level still to set
        await amp.Run(quiet);
        Assert.Equal(-60, amp.State.VolumeDb);
        await amp.Run(quiet);
        Assert.Equal((Input.Usb, -45.0), (amp.State.Input, amp.State.VolumeDb!.Value));
        await amp.Run(quiet);
        await amp.Run(new Mode { Name = "Dark", Led = Switch.Off });
        await amp.Run(new Mode { Name = "Dark", Led = Switch.Off });
        Assert.Equal((true, Input.Usb, -60.0), (amp.State.Led, amp.State.Input, amp.State.VolumeDb!.Value));

        // Nothing goes up above the ceiling.
        await amp.Nudge(6);
        amp.Limits = new Limits { HeadphonesCeilingDb = -58 };
        await amp.Run(quiet); // −54, above the ceiling of now, down to −60
        await amp.Run(quiet);
        Assert.Equal(-58, amp.State.VolumeDb);
    }

    [Fact]
    public async Task A_mode_that_is_already_so_has_nothing_to_go_back_to()
    {
        var (amp, seen, _) = await Connected();
        var usb = new Mode { Name = "Desk", Input = Input.Usb, Output = Output.Headphones };
        Assert.True(usb.Matches(amp.State));
        seen.Clear();
        await amp.Run(usb);
        Assert.False(amp.State.CanGoBack);
        Assert.Empty(seen);
    }

    [Fact]
    public async Task A_newer_target_replaces_an_older_one_and_mute_ends_a_rise()
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.FromMilliseconds(20) };
        amp.Start();
        await amp.Nudge(-28); // −60
        var up = amp.MoveTo(0);
        await Task.Delay(70, TestContext.Current.CancellationToken);
        await amp.Hold();
        var heldAt = amp.State.VolumeDb!.Value;
        Assert.InRange(heldAt, -60, -1); // let go on the way up: it stops where it is
        await amp.MoveTo(-50); // a newer target, whichever way, replaces what there was
        await up;
        Assert.Equal(-50, amp.State.VolumeDb);

        up = amp.MoveTo(0);
        await Task.Delay(70, TestContext.Current.CancellationToken);
        await amp.SetMuted(true);
        await up;
        Assert.True(amp.State.Muted);
        Assert.InRange(amp.State.VolumeDb!.Value, -50, -1); // wherever it had got to; not the 0 dB it was heading for
    }

    [Fact]
    public async Task An_amp_that_cannot_be_reached_takes_no_commands()
    {
        var (amp, _, _) = await Connected();
        await amp.Pretend(Link.NotFound);
        await amp.Nudge(5);
        await amp.Select(Output.Speakers);
        await amp.Pretend(Link.Connected);
        Assert.Equal((Output.Headphones, -32.0), (amp.State.Output, amp.State.VolumeDb!.Value));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}
