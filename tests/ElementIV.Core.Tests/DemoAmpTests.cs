using Xunit;

namespace ElementIV.Tests;

/// <summary>The rules any amp behind <see cref="IAmp"/> has to keep, shown on the one that lives in memory.</summary>
public class DemoAmpTests
{
    private static async Task<(DemoAmp Amp, List<AmpState> Seen, List<Notice> Told)> Connected(Limits? limits = null)
    {
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, Limits = limits ?? new Limits() };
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
