using System.Diagnostics;
using System.Text.Json.Nodes;
using ElementIV.Serial;
using ElementIV.Tests.Sim;
using Xunit;

namespace ElementIV.Tests;

/// <summary>
/// The amp as the app drives it, against the simulated Element IV: the situations the Stream Deck
/// plugin's end-to-end tests put the plugin in, as far as they are about the amp and not about the deck.
/// </summary>
public sealed class ElementAmpTests : IAsyncDisposable
{
    private const string Headphone = SimElement.Headphone, Rca = SimElement.Rca;

    private static readonly AmpTimings Fast = new()
    {
        Device = new DeviceTimings
        {
            CommandSpacing = TimeSpan.FromMilliseconds(3), ReplyTimeout = TimeSpan.FromMilliseconds(200), IdleClose = TimeSpan.Zero,
            FlushWait = TimeSpan.FromMilliseconds(20), SignalSettle = TimeSpan.FromMilliseconds(1),
            DriverTimeout = TimeSpan.FromMilliseconds(200), OpenTimeout = TimeSpan.FromMilliseconds(500),
        },
        Fresh = TimeSpan.FromMilliseconds(150), JustRead = TimeSpan.FromMilliseconds(30),
        RetryFirst = TimeSpan.FromMilliseconds(40), RetryGoneMax = TimeSpan.FromMilliseconds(80), RetryMax = TimeSpan.FromMilliseconds(120),
        SelfTestDelay = TimeSpan.FromMilliseconds(10), DisconnectGrace = TimeSpan.FromMilliseconds(40),
    };

    /// <summary>What a self-test would find on this simulated amp, so that most tests need not sit through one.</summary>
    private static readonly AmpMemory Tested = new() { Capabilities = new Capabilities() };

    private readonly SimElement _sim = new();
    private readonly List<Notice> _told = [];
    private readonly List<string> _log = [];
    private readonly List<ElementAmp> _amps = [];
    private VolatileAmpMemory _memory = new(Tested);

    public async ValueTask DisposeAsync()
    {
        foreach (var amp in _amps) await amp.DisposeAsync();
    }

    private ElementAmp Amp(AmpTimings? timings = null, Limits? limits = null)
    {
        var amp = new ElementAmp(_sim, _memory, timings ?? Fast, line => { lock (_log) _log.Add(line); }) { Limits = limits ?? new Limits() };
        amp.Noticed += notice => { lock (_told) _told.Add(notice); };
        _amps.Add(amp);
        return amp;
    }

    private async Task<ElementAmp> Connected(AmpTimings? timings = null, Limits? limits = null)
    {
        var amp = Amp(timings, limits);
        amp.Start();
        await Until(() => amp.State is { Link: Link.Connected, VolumeDb: not null, Profiles.Count: > 0 });
        return amp;
    }

    private static async Task Until(Func<bool> condition, int milliseconds = 4000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < milliseconds) await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.True(condition(), "what was waited for did not happen");
    }

    /// <summary>Long enough for a reading to count as old: somebody may have been at the amp.</summary>
    private static Task Pause() => Task.Delay(Fast.Fresh + TimeSpan.FromMilliseconds(80), TestContext.Current.CancellationToken);

    private List<SimElement.Entry> Sent(string action) => _sim.Since(0).Where(entry => entry.Action == action).ToList();

    private static string? Written(SimElement.Entry entry, params string[] path) => Tree.Text(entry.Command["Configuration"], path);

    // ---- Volume

    [Fact]
    public async Task The_ceiling_holds_against_the_amps_real_level_after_its_knob_was_turned()
    {
        var amp = await Connected(limits: new Limits { SpeakersCeilingDb = -10 });
        Assert.Equal(-30, amp.State.VolumeDb);
        await Pause();
        _sim.TurnKnobTo(-9.5); // by hand, above the ceiling the app keeps
        await amp.Nudge(3);
        Assert.Equal(-9.5, _sim.Volume[Rca]); // not raised: the level was asked for first, and the remembered −30 was not trusted
        Assert.Equal(-9.5, amp.State.VolumeDb);
        Assert.Empty(Sent("UpdateVolume"));

        await amp.Nudge(-2); // a level above the ceiling can still be turned down
        Assert.Equal(-11.5, _sim.Volume[Rca]);
        await amp.Nudge(5);
        await Until(() => _sim.Volume[Rca] == -10);
        Assert.Equal(-9.5, _sim.Peak[Rca]);
    }

    [Fact]
    public async Task The_wheel_drives_the_output_the_amps_own_button_selected()
    {
        var amp = await Connected();
        await Pause();
        _sim.PressKnob(); // headphones are live now, and the app has not been told
        await amp.Nudge(-3);
        Assert.Equal((-43.0, -30.0), (_sim.Volume[Headphone], _sim.Volume[Rca]));
        Assert.Equal((Output.Headphones, -43.0), (amp.State.Output, amp.State.VolumeDb));
    }

    [Fact]
    public async Task A_step_whose_answer_is_lost_runs_exactly_once()
    {
        var amp = await Connected();
        _sim.DropReplies = 1;
        await amp.Nudge(-4);
        Assert.Equal(-34, _sim.Volume[Rca]); // not −38: the level showed that the amp had heard it
        Assert.Equal(-34, amp.State.VolumeDb);
        Assert.Single(Sent("UpdateVolume"));
    }

    [Fact]
    public async Task Turning_up_while_the_amp_does_not_answer_does_not_come_all_at_once_later()
    {
        var amp = await Connected();
        _sim.Silent = true;
        await amp.Nudge(4);
        await amp.Nudge(4);
        await Until(() => amp.State.Link == Link.NoReply);
        for (var i = 0; i < 5; i++) await amp.Nudge(2); // turned at an amp that is away: not kept
        _sim.Silent = false;
        await Until(() => amp.State.Link == Link.Connected);
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.Equal(-30, _sim.Volume[Rca]);
        Assert.Empty(Sent("UpdateVolume"));
    }

    [Fact]
    public async Task A_burst_of_upward_turns_rises_in_small_steps_and_no_further_than_the_lead()
    {
        // The amp is slow to answer here, so that the whole burst is in before the first step has
        // been heard. Turns that come later are measured against the level that is heard by then.
        var patient = Fast with { Device = Fast.Device with { ReplyTimeout = TimeSpan.FromSeconds(3) } };
        var amp = await Connected(patient);
        _sim.ReplyDelay = TimeSpan.FromMilliseconds(300);
        var burst = Enumerable.Range(0, 100).Select(_ => amp.Nudge(1)).ToArray(); // a wheel that spins freely
        await Task.WhenAll(burst);
        await Until(() => _sim.Volume[Rca] == -30 + Volume.MaxLeadDb);
        await Task.Delay(500, TestContext.Current.CancellationToken); // longer than a step takes: nothing more is on its way
        Assert.Equal(-24, _sim.Volume[Rca]);
        Assert.Equal([1, 2, 2, 1], Sent("UpdateVolume").Select(entry => (double)entry.Command["Delta"]!)); // the first notch at once, the rest at the pace of a rise
    }

    [Fact]
    public async Task Down_is_in_big_steps_and_up_in_small_ones()
    {
        var amp = await Connected();
        await amp.MoveTo(-55);
        Assert.Equal([-10, -10, -5], Sent("UpdateVolume").Select(entry => (double)entry.Command["Delta"]!));
        await amp.MoveTo(-50);
        Assert.Equal(-50, amp.State.VolumeDb);
        Assert.Equal([2, 2, 1], Sent("UpdateVolume").Skip(3).Select(entry => (double)entry.Command["Delta"]!));
    }

    [Fact]
    public async Task Letting_go_a_turn_down_or_a_mute_ends_a_rise()
    {
        var slow = Fast with { Device = Fast.Device with { CommandSpacing = TimeSpan.FromMilliseconds(40) } };
        var amp = await Connected(slow);
        var rise = amp.MoveTo(0);
        await Until(() => _sim.Volume[Rca] >= -26);
        await amp.Hold(); // the pointer lets go
        await rise;
        var held = _sim.Volume[Rca];
        Assert.InRange(held, -26, -18);
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.Equal(held, _sim.Volume[Rca]); // and it stays there: no step back, none further

        rise = amp.MoveTo(0);
        await Until(() => _sim.Volume[Rca] >= held + 2);
        await amp.Nudge(-1);
        await rise;
        var after = _sim.Volume[Rca];
        Assert.InRange(after, held, held + 8);

        rise = amp.MoveTo(0);
        await Until(() => _sim.Volume[Rca] >= after + 2);
        await amp.SetMuted(true);
        await rise;
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.True(_sim.Muted(Rca));
        Assert.InRange(_sim.Volume[Rca], after + 2, after + 8); // nowhere near the 0 dB it was heading for
    }

    [Fact]
    public async Task While_the_level_rises_the_state_says_where_it_is_heading_until_it_gets_there_or_is_let_go()
    {
        var slow = Fast with { Device = Fast.Device with { CommandSpacing = TimeSpan.FromMilliseconds(40) } };
        var amp = await Connected(slow);
        var seen = Watch(amp);
        Assert.Null(amp.State.RisingTo);
        await amp.MoveTo(-20);
        Assert.Contains(seen.ToList(), state => state.RisingTo == -20 && state.VolumeDb < -20); // on its way
        Assert.Equal((-20.0, (double?)null), (amp.State.VolumeDb!.Value, amp.State.RisingTo)); // and there

        var rise = amp.MoveTo(0);
        await Until(() => amp.State.VolumeDb >= -16);
        Assert.Equal(0, amp.State.RisingTo);
        await amp.Hold(); // the pointer lets go
        await rise;
        Assert.Null(amp.State.RisingTo);
        await amp.MoveTo(-40); // down is at once: nothing to show on the way
        Assert.DoesNotContain(seen.ToList(), state => state.RisingTo is { } heading && heading < state.VolumeDb);
    }

    [Fact]
    public async Task Turns_upward_say_where_they_are_heading_and_that_is_no_higher_than_the_ceiling()
    {
        var slow = Fast with { Device = Fast.Device with { CommandSpacing = TimeSpan.FromMilliseconds(40) } };
        var amp = await Connected(slow, limits: new Limits { SpeakersCeilingDb = -27 });
        var seen = Watch(amp);
        await amp.Nudge(5); // from −30: 2 dB, then the last one to the ceiling
        await Until(() => amp.State.VolumeDb == -27 && amp.State.RisingTo is null);
        Assert.Contains(seen.ToList(), state => state.RisingTo == -27 && state.VolumeDb == -28);
        Assert.DoesNotContain(seen.ToList(), state => state.RisingTo > -27);
    }

    [Fact]
    public async Task A_reading_includes_the_level_of_the_output_that_is_not_live()
    {
        _sim.Volume[Headphone] = -33;
        var amp = await Connected();
        await Until(() => amp.State.HeadphonesDb is not null);
        Assert.Equal((Output.Speakers, -30.0, -33.0), (amp.State.Output, amp.State.SpeakersDb!.Value, amp.State.HeadphonesDb!.Value));
        _sim.TurnKnobTo(-35.5, Headphone); // in JDS Labs Core, say
        await Pause();
        await amp.Refresh();
        await Until(() => amp.State.HeadphonesDb == -35.5);
    }

    [Fact]
    public async Task The_state_says_while_the_port_is_open_and_once_it_is_given_back_when_the_amp_last_answered()
    {
        var before = DateTimeOffset.UtcNow;
        var amp = await Connected(Fast with { Device = Fast.Device with { IdleClose = TimeSpan.FromMilliseconds(100) } });
        var seen = Watch(amp);
        await Until(() => !amp.State.PortOpen); // given back after a moment of quiet
        var closed = amp.State.ReadAt;
        Assert.NotNull(closed);
        Assert.InRange(closed.Value, before, DateTimeOffset.UtcNow);

        await amp.SetLoudness(true); // talking to it again
        Assert.Contains(seen.ToList(), state => state is { PortOpen: true, ReadAt: null });
        await Until(() => !amp.State.PortOpen);
        Assert.True(amp.State.ReadAt > closed); // the newest answer
    }

    /// <summary>Every state the amp publishes from now on.</summary>
    private static IReadOnlyCollection<AmpState> Watch(IAmp amp)
    {
        var seen = new System.Collections.Concurrent.ConcurrentQueue<AmpState>();
        amp.Changed += seen.Enqueue;
        return seen;
    }

    // ---- Switching outputs

    [Fact]
    public async Task Headphones_are_turned_down_before_they_can_be_heard()
    {
        _sim.Volume[Headphone] = -20;
        var amp = await Connected();
        await amp.Select(Output.Headphones);
        var theSwitch = Assert.Single(Sent("Update"), entry => Written(entry, "General", "Output Mode") == Headphone);
        Assert.Equal(-40, theSwitch.Headphone); // at the moment they went live
        Assert.Equal((Output.Headphones, -40.0), (amp.State.Output, amp.State.VolumeDb));
        var notice = Assert.Single(_told);
        Assert.Equal(("Switched to headphones", "Their volume was lowered from −20.0 to −40.0 dB before the switch."), (notice.Title, notice.Text));
        Assert.Equal(-20, notice.TurnedDownFrom); // what the widget says in a few words
    }

    [Fact]
    public async Task Headphones_that_are_quiet_enough_and_speakers_come_on_as_they_are()
    {
        _sim.Volume[Headphone] = -52;
        var amp = await Connected();
        await amp.Select(Output.Headphones);
        await amp.Select(Output.Speakers);
        Assert.Empty(Sent("UpdateVolume"));
        Assert.Empty(_told);
        Assert.Equal((-52.0, -30.0), (_sim.Volume[Headphone], _sim.Volume[Rca]));
    }

    [Fact]
    public async Task The_output_stays_where_it_is_when_the_headphones_cannot_be_turned_down()
    {
        _sim.Volume[Headphone] = -20;
        _sim.VolumeStuck = true;
        var amp = await Connected();
        await amp.Select(Output.Headphones);
        Assert.Equal(Rca, _sim.Output);
        Assert.Empty(Sent("Update"));
        Assert.True(Assert.Single(_told).IsFailure);
        Assert.Contains("nothing was switched", _told[0].Text);
    }

    // ---- Mute

    [Fact]
    public async Task Mute_keeps_the_level_spares_the_flash_and_gives_the_users_own_offset_back()
    {
        _sim.Settings["DSP"]![Rca]!["Output Offset"]!["Offset"] = -3; // set in JDS Labs' app
        var amp = await Connected();
        await amp.SetMuted(true);
        Assert.True(_sim.Muted(Rca));
        Assert.True(amp.State.Muted);
        Assert.Equal(-30, amp.State.VolumeDb);
        Assert.Equal(-3, _memory.Value.SpeakersOffsetBeforeMute); // on record before the amp was muted
        Assert.Equal("Audition", _sim.Log.Last(entry => entry.Action is "Update" or "Audition").Action);

        await amp.SetMuted(false);
        Assert.Equal(-3, _sim.Offset(Rca));
        Assert.False(amp.State.Muted);
        Assert.Empty(Sent("Update")); // nothing of this was written to the flash
    }

    [Fact]
    public async Task The_offset_under_a_mute_survives_a_restart_and_a_mute_from_elsewhere_ends_at_zero()
    {
        _sim.Settings["DSP"]![Rca]!["Output Offset"]!["Offset"] = -4.5;
        var first = await Connected();
        await first.SetMuted(true);
        await first.DisposeAsync();

        _memory = new VolatileAmpMemory(_memory.Value); // what was on disk
        var second = await Connected();
        Assert.True(second.State.Muted);
        await second.SetMuted(false);
        Assert.Equal(-4.5, _sim.Offset(Rca));

        _sim.Settings["DSP"]![Headphone]!["Output Offset"]!["Offset"] = -127.5; // muted by something that left no record
        _sim.PressKnob();
        await Pause();
        await second.SetMuted(false);
        Assert.Equal(0, _sim.Offset(Headphone));
    }

    [Fact]
    public async Task A_mute_pressed_on_an_amp_that_is_muted_already_keeps_the_offset_on_record()
    {
        // The amp writes its numbers its own way: -127.50 is as muted as -127.5.
        _memory = new VolatileAmpMemory(Tested with { SpeakersOffsetBeforeMute = -3 });
        _sim.Settings["DSP"]![Rca]!["Output Offset"]!["Offset"] = JsonNode.Parse("-127.50");
        var amp = await Connected();
        Assert.True(amp.State.Muted);
        await amp.SetMuted(true);
        Assert.Equal(-3, _memory.Value.SpeakersOffsetBeforeMute); // not overwritten with the mute itself
        Assert.DoesNotContain(_sim.Since(0), entry => entry.Action is "Update" or "Audition"); // and nothing written: it is so already
        await amp.SetMuted(false);
        Assert.Equal(-3, _sim.Offset(Rca));
    }

    // ---- The other settings

    [Fact]
    public async Task Input_filter_loudness_and_crossfeed_are_written_where_they_belong()
    {
        var amp = await Connected();
        await amp.Select(Input.Optical);
        await amp.Select(DacFilter.MinimumPhase);
        await amp.SetLoudness(true);
        await amp.SetCrossfeed(true);
        Assert.Equal("SPDIF", (string)_sim.Settings["General"]!["Input Mode"]!);
        Assert.Equal("MIN PHASE", (string)_sim.Settings["DAC"]!["DAC Filter"]!);
        Assert.Equal(("ON", "OFF"), ((string)_sim.Settings["DSP"]![Rca]!["Loudness"]!["Enabled"]!, (string)_sim.Settings["DSP"]![Headphone]!["Loudness"]!["Enabled"]!)); // the live output's, not both
        Assert.Equal("ON", (string)_sim.Settings["DSP"]![Rca]!["Crossfeed"]!["Enabled"]!);
        var state = amp.State;
        Assert.Equal((Input.Optical, DacFilter.MinimumPhase, true, true), (state.Input, state.Filter, state.Loudness, state.Crossfeed));
        // One setting per write, as a plain value: what JDS Labs' own app sends.
        Assert.Equal("""{"DSP":{"RCA":{"Loudness":{"Enabled":"ON"}}}}""", Sent("Update")[2].Command["Configuration"]!.ToJsonString());
    }

    [Fact]
    public async Task The_led_comes_back_the_way_the_user_had_it()
    {
        _sim.Settings["UI"]!["LED Mode"] = "5 MIN STANDBY";
        var amp = await Connected();
        Assert.True(amp.State.Led);
        await amp.SetLed(false);
        Assert.Equal("OFF", (string)_sim.Settings["UI"]!["LED Mode"]!);
        Assert.False(amp.State.Led);
        await amp.SetLed(true);
        Assert.Equal("5 MIN STANDBY", (string)_sim.Settings["UI"]!["LED Mode"]!);
    }

    [Fact]
    public async Task What_is_already_so_is_not_written_again_even_when_the_app_had_not_heard_of_it()
    {
        var amp = await Connected();
        Assert.False(amp.State.Loudness);
        _sim.Settings["DSP"]![Rca]!["Loudness"]!["Enabled"] = "ON"; // switched on in JDS Labs' app meanwhile
        await Pause();
        await amp.SetLoudness(true);
        Assert.True(amp.State.Loudness); // the reading was corrected
        Assert.Empty(Sent("Update")); // and there was nothing to write
    }

    // ---- EQ profiles

    [Fact]
    public async Task Profiles_belong_to_an_output_and_what_one_brings_along_is_read_again()
    {
        var amp = await Connected();
        Assert.Equal([Output.Headphones, Output.Headphones, Output.Speakers, Output.Speakers], amp.State.Profiles.Select(profile => profile.For!.Value));
        Assert.Equal("2", amp.State.ActiveProfile); // the speakers' own, as they are live
        _sim.ProfileBrings[3] = new JsonObject { ["Loudness"] = new JsonObject { ["Enabled"] = "ON" } };
        await amp.ActivateProfile("3");
        Assert.Equal("3", amp.State.ActiveProfile);
        Assert.True(amp.State.Loudness);

        await amp.ActivateProfile("42");
        var notice = Assert.Single(_told);
        Assert.Equal((true, "The amp said no"), (notice.IsFailure, notice.Title));
        Assert.Equal("3", amp.State.ActiveProfile);
    }

    // ---- Modes

    [Fact]
    public async Task A_mode_is_quiet_before_it_is_live_and_sets_everything_in_order()
    {
        _sim.Volume[Headphone] = -20;
        var amp = await Connected();
        var before = _sim.Since(0).Count;
        await amp.Run(new Mode { Name = "Game", Input = Input.Optical, Output = Output.Headphones, ProfileId = "1", VolumeDb = -45 });
        var did = _sim.Since(before).Where(entry => entry.Action is "UpdateVolume" or "ActivateProfile" or "Update").ToList();
        Assert.Equal(["UpdateVolume", "UpdateVolume", "UpdateVolume", "ActivateProfile", "Update", "Update"], did.Select(entry => entry.Action));
        Assert.Equal("SPDIF", Written(did[4], "General", "Input Mode"));
        Assert.Equal(Headphone, Written(did[5], "General", "Output Mode"));
        Assert.Equal(-45, did[5].Headphone); // when they went live
        var state = amp.State;
        Assert.Equal((Output.Headphones, Input.Optical, "1", -45.0), (state.Output, state.Input, state.ActiveProfile, state.VolumeDb!.Value));
        Assert.Empty(_told); // the level was the mode's own choice: nothing to explain
    }

    [Fact]
    public async Task A_mode_without_a_level_brings_headphones_on_at_their_start_level()
    {
        _sim.Volume[Headphone] = -12;
        var amp = await Connected();
        await amp.Run(new Mode { Name = "Music", Output = Output.Headphones });
        Assert.Equal(-40, Assert.Single(Sent("Update")).Headphone);
        Assert.Equal("Switched to headphones", Assert.Single(_told).Title);
    }

    [Fact]
    public async Task In_a_mode_turning_up_comes_last()
    {
        _sim.Volume[Headphone] = -60;
        var amp = await Connected();
        var before = _sim.Since(0).Count;
        await amp.Run(new Mode { Name = "Desk", Output = Output.Headphones, VolumeDb = -50, Loudness = Switch.On, Crossfeed = Switch.On, Led = Switch.Off });
        var did = _sim.Since(before).Where(entry => entry.Action is "UpdateVolume" or "Update").ToList();
        Assert.Equal(["Update", "Update", "Update", "Update", "UpdateVolume"], did.Select(entry => entry.Action));
        Assert.Equal(Headphone, Written(did[0], "General", "Output Mode"));
        Assert.Equal("ON", Written(did[1], "DSP", Headphone, "Loudness", "Enabled")); // on the output it switched to
        Assert.Equal("ON", Written(did[2], "DSP", Headphone, "Crossfeed", "Enabled"));
        Assert.Equal("OFF", Written(did[3], "UI", "LED Mode"));
        Assert.All(did.Take(4), entry => Assert.Equal(-60, entry.Headphone)); // all of it before it got louder
        Assert.Equal(-50, _sim.Volume[Headphone]);
        Assert.Equal("OFF", (string)_sim.Settings["DSP"]![Rca]!["Loudness"]!["Enabled"]!);
    }

    [Fact]
    public async Task A_mode_stops_before_anything_is_switched_when_its_profile_is_gone_or_the_firmware_lacks_a_setting()
    {
        _sim.Volume[Headphone] = -20;
        var amp = await Connected();
        await amp.Run(new Mode { Name = "Gone", Input = Input.Optical, Output = Output.Headphones, ProfileId = "42" });
        Assert.Empty(Sent("Update"));
        Assert.Equal((Rca, "USB"), (_sim.Output, (string)_sim.Settings["General"]!["Input Mode"]!));
        Assert.Equal("The amp said no", Assert.Single(_told).Title);

        ((JsonObject)_sim.Settings["DSP"]![Headphone]!).Remove("Crossfeed"); // a firmware without crossfeed
        await Pause();
        var before = _sim.Since(0).Count;
        await amp.Run(new Mode { Name = "Old", Output = Output.Headphones, Crossfeed = Switch.On, VolumeDb = -50 });
        Assert.DoesNotContain(_sim.Since(before), entry => entry.Action is "Update" or "UpdateVolume");
        Assert.Equal(2, _told.Count);
        Assert.Contains("no setting", _told[1].Text);

        await amp.Run(new Mode { Name = "Empty" });
        Assert.Equal("Nothing is chosen for this mode.", _told[2].Text);
    }

    [Fact]
    public async Task A_mode_that_switches_the_led_on_brings_back_the_users_own_way_of_it()
    {
        _sim.Settings["UI"]!["LED Mode"] = "WITH SCREEN";
        var amp = await Connected();
        await amp.Run(new Mode { Name = "Night", Led = Switch.Off });
        Assert.Equal("OFF", (string)_sim.Settings["UI"]!["LED Mode"]!);
        await amp.Run(new Mode { Name = "Day", Led = Switch.On });
        Assert.Equal("WITH SCREEN", (string)_sim.Settings["UI"]!["LED Mode"]!);
    }

    // ---- A second press of a mode goes back

    /// <summary>Everything about the simulated amp that a mode could have changed, in one piece of text.</summary>
    private string Whole() =>
        $"{_sim.Settings.ToJsonString()} hp {_sim.Volume[Headphone]} rca {_sim.Volume[Rca]} profiles {string.Join(",", _sim.Profiles.Where(profile => profile.Active).Select(profile => profile.Id))}";

    private List<SimElement.Entry> Changes(int since) => _sim.Since(since).Where(entry => entry.Action is "UpdateVolume" or "ActivateProfile" or "Update" or "Audition").ToList();

    private void Activate(int id)
    {
        var chosen = _sim.Profiles.Find(profile => profile.Id == id)!;
        for (var i = 0; i < _sim.Profiles.Count; i++)
            if (_sim.Profiles[i].Type == chosen.Type) _sim.Profiles[i] = _sim.Profiles[i] with { Active = _sim.Profiles[i].Id == id };
    }

    [Fact]
    public async Task A_second_press_of_a_mode_goes_back_to_how_the_amp_was_set_and_does_it_in_the_safe_order()
    {
        // The user's own setup: headphones on USB at −25, with their second profile.
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -25;
        Activate(1);
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers, ProfileId = "3", Loudness = Switch.On };

        await amp.Run(game);
        Assert.True(game.Matches(amp.State));
        Assert.True(amp.State.CanGoBack);
        Assert.Equal((Rca, "SPDIF", -25.0), (_sim.Output, (string)_sim.Settings["General"]!["Input Mode"]!, _sim.Volume[Headphone]));

        var before = _sim.Since(0).Count;
        await amp.Run(game);
        var did = Changes(before);
        // Quieter first, the EQ, what is the speakers' own while they are still live, input, output, and louder last.
        Assert.Equal(["UpdateVolume", "UpdateVolume", "ActivateProfile", "Update", "Update", "Update", "UpdateVolume", "UpdateVolume"], did.Select(entry => entry.Action));
        Assert.Equal((Rca, "OFF"), (did[3].Output, Written(did[3], "DSP", Rca, "Loudness", "Enabled")));
        Assert.Equal("USB", Written(did[4], "General", "Input Mode"));
        Assert.Equal(Headphone, Written(did[5], "General", "Output Mode"));
        Assert.Equal(-40, did[5].Headphone); // when they went live: no louder than headphones may come on
        Assert.Equal(-25, _sim.Volume[Headphone]); // and then up to where they were
        Assert.Equal(-25, _sim.Peak[Headphone]);
        Assert.Equal(custom, Whole()); // as if the mode had never been pressed
        Assert.False(amp.State.CanGoBack);
        Assert.Null(_memory.Value.Home);
        Assert.Empty(_told);

        // The next press sets the mode again, and the one after that goes back again.
        await amp.Run(game);
        Assert.True(game.Matches(amp.State) && amp.State.CanGoBack);
        await amp.Run(game);
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task From_one_mode_to_the_next_what_is_remembered_stays_the_setup_from_before_any_of_them()
    {
        _sim.Settings["UI"]!["LED Mode"] = "5 MIN STANDBY";
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var movies = new Mode { Name = "Movies", Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On, Led = Switch.Off };
        var music = new Mode { Name = "Music", Input = Input.Usb, Output = Output.Headphones, ProfileId = "1" };

        await amp.Run(game);
        await amp.Run(movies);
        await amp.Run(music);
        Assert.True(music.Matches(amp.State) && amp.State.CanGoBack);
        Assert.False(game.Matches(amp.State) || movies.Matches(amp.State));
        Assert.NotEqual(custom, Whole());

        await amp.Run(music); // pressed again: not back to Movies, and not to Game
        Assert.Equal(custom, Whole());
        Assert.Equal("5 MIN STANDBY", (string)_sim.Settings["UI"]!["LED Mode"]!); // the LED in its own way of being on
        Assert.False(amp.State.CanGoBack);

        // A mode of the row that is pressed again later is set like any other, and leads back like any other.
        await amp.Run(game);
        await amp.Run(music);
        await amp.Run(game); // from Music's headphones to the speakers again
        Assert.True(game.Matches(amp.State) && amp.State.CanGoBack);
        Assert.Equal(1, _sim.Profiles.Single(profile => profile is { Type: Headphone, Active: true }).Id); // what Music set and Game leaves alone
        await amp.Run(game);
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task A_mode_that_is_in_use_because_another_one_set_the_same_things_leads_back_just_the_same()
    {
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var movies = new Mode { Name = "Movies", Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On };
        await amp.Run(movies);
        Assert.True(game.Matches(amp.State)); // lit along with Movies: it sets nothing that Movies does not
        await amp.Run(game);
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task Of_two_modes_in_use_at_once_the_one_with_a_level_still_to_set_is_set_and_does_not_lead_back()
    {
        var amp = await Connected(); // the speakers at −30
        var custom = Whole();
        var day = new Mode { Name = "Day", Output = Output.Speakers, VolumeDb = -25 };
        var night = new Mode { Name = "Night", Output = Output.Speakers, VolumeDb = -45 };
        await amp.Run(day);
        Assert.Equal(-25, _sim.Volume[Rca]);
        Assert.True(night.Matches(amp.State)); // in use along with Day: the level does not count for that
        Assert.True(day.LeadsBack(amp.State, amp.Limits));
        Assert.False(night.LeadsBack(amp.State, amp.Limits));

        await amp.Run(night); // so this turns it down, and does not go back
        Assert.Equal(-45, _sim.Volume[Rca]);
        await amp.Nudge(3); // where the level of the mode set last is turned to is the volume control's business
        Assert.True(night.LeadsBack(amp.State, amp.Limits));
        Assert.False(day.LeadsBack(amp.State, amp.Limits));
        await amp.Run(night);
        Assert.Equal(custom, Whole()); // the −30 from before the two

        // What was turned at the amp itself counts for this: at Night's level, Night has nothing to set.
        await amp.Run(day);
        await Pause();
        _sim.TurnKnobTo(-45);
        await amp.Run(night);
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task A_mode_the_amp_was_already_set_like_has_nothing_to_go_back_to_and_is_what_the_next_one_goes_back_to()
    {
        _sim.Settings["General"]!["Input Mode"] = "SPDIF"; // Game's setup, made by hand or by another program
        var amp = await Connected();
        var gameSetup = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var movies = new Mode { Name = "Movies", Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On };
        Assert.True(game.Matches(amp.State));
        Assert.False(amp.State.CanGoBack);

        var before = _sim.Since(0).Count;
        await amp.Run(game);
        Assert.Empty(Changes(before)); // nothing to set, nothing to go back to
        Assert.False(amp.State.CanGoBack);
        Assert.Null(_memory.Value.Home);

        await amp.Run(movies);
        Assert.True(amp.State.CanGoBack);
        await amp.Run(movies);
        Assert.Equal(gameSetup, Whole());
        Assert.True(game.Matches(amp.State));
    }

    [Fact]
    public async Task Something_set_by_hand_ends_the_row_and_the_next_mode_remembers_the_setup_it_is_pressed_from()
    {
        var amp = await Connected();
        var game = new Mode { Name = "Game", Input = Input.Optical, Crossfeed = Switch.On };
        var movies = new Mode { Name = "Movies", Input = Input.Optical, Loudness = Switch.On };
        await amp.Run(game);
        Assert.True(amp.State.CanGoBack);

        await amp.Select(Input.Usb); // by hand: Game is no longer in use, and this is a setup of the user's own
        Assert.False(game.Matches(amp.State));
        Assert.False(amp.State.CanGoBack);
        var own = Whole();
        Assert.Contains("\"Crossfeed\":{\"Enabled\":\"ON\"", own);

        await amp.Run(movies);
        await amp.Run(movies);
        Assert.Equal(own, Whole()); // crossfeed is still on: what Game had found before it is no longer where a press leads
    }

    [Fact]
    public async Task Turning_the_volume_does_not_end_the_row_and_on_the_way_back_only_the_live_output_is_turned_up()
    {
        var amp = await Connected(); // speakers at −30, headphones at −40
        var night = new Mode { Name = "Night", Output = Output.Headphones, VolumeDb = -45, Led = Switch.Off };
        await amp.Run(night);
        Assert.Equal(-45, _sim.Volume[Headphone]);
        await amp.Nudge(3);
        Assert.True(night.Matches(amp.State) && amp.State.CanGoBack); // the level is the volume control's business

        await amp.Run(night);
        Assert.Equal((Rca, -30.0, "ON"), (_sim.Output, _sim.Volume[Rca], (string)_sim.Settings["UI"]!["LED Mode"]!));
        Assert.Equal(-42, _sim.Volume[Headphone]); // quieter than they were before the mode, and not live: left alone

        // Louder than they were before the mode: turned down to that.
        await amp.Run(night);
        await amp.Nudge(5);
        await amp.Nudge(4);
        Assert.Equal(-36, _sim.Volume[Headphone]);
        await amp.Run(night);
        Assert.Equal(-42, _sim.Volume[Headphone]);
        Assert.Equal(-36, _sim.Peak[Headphone]);
    }

    [Fact]
    public async Task The_output_that_is_being_listened_to_is_not_turned_up_to_a_level_from_modes_ago()
    {
        // The user's own setup: the headphones at −25.
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -25;
        var amp = await Connected();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var music = new Mode { Name = "Music", Output = Output.Headphones, Crossfeed = Switch.On };
        await amp.Run(game);
        await amp.Run(music);
        Assert.Equal(-40, _sim.Volume[Headphone]); // they came on quietly
        await amp.Nudge(5); // and were turned to taste
        Assert.Equal(-35, _sim.Volume[Headphone]);

        var before = _sim.Since(0).Count;
        await amp.Run(music); // back: the headphones stay live
        Assert.Equal((Headphone, "USB", "OFF"), (_sim.Output, (string)_sim.Settings["General"]!["Input Mode"]!, (string)_sim.Settings["DSP"]![Headphone]!["Crossfeed"]!["Enabled"]!));
        Assert.Equal(-35, _sim.Volume[Headphone]); // not the −25 of before the modes: that is ten decibels up, in the ears, on one click
        Assert.DoesNotContain(Changes(before), entry => entry.Action == "UpdateVolume");
        Assert.False(amp.State.CanGoBack);
    }

    [Fact]
    public async Task An_output_that_comes_back_is_turned_up_to_where_it_is_set_now_and_never_above_where_it_was_before_the_modes()
    {
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -25;
        var amp = await Connected();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Speakers };
        var music = new Mode { Name = "Music", Output = Output.Headphones, Crossfeed = Switch.On };

        // Quieter now than before the modes: other headphones, say, since the morning.
        await amp.Run(game);
        await amp.Run(music);
        await amp.Nudge(5); // −35
        await amp.Run(game);
        var before = _sim.Since(0).Count;
        await amp.Run(game); // back to the headphones
        var did = Changes(before);
        Assert.Equal(-40, did.First(entry => Written(entry, "General", "Output Mode") == Headphone).Headphone); // when they went live
        Assert.Equal(-35, _sim.Volume[Headphone]); // up again to where they were set, not to the −25 of the morning
        Assert.All(did, entry => Assert.True(entry.Headphone <= -35));
        Assert.Equal((Headphone, "USB"), (_sim.Output, (string)_sim.Settings["General"]!["Input Mode"]!));

        // Louder now than before the modes: it comes back no louder than it was then.
        await amp.Run(game); // remembered from here: the headphones at −35
        await amp.Run(music);
        for (var i = 0; i < 4; i++) await amp.Nudge(5);
        Assert.Equal(-20, _sim.Volume[Headphone]);
        await amp.Run(game);
        before = _sim.Since(0).Count;
        await amp.Run(game);
        did = Changes(before);
        Assert.Equal(-40, did.First(entry => Written(entry, "General", "Output Mode") == Headphone).Headphone);
        Assert.Equal(-35, _sim.Volume[Headphone]);
        Assert.All(did.Where(entry => entry.Action == "UpdateVolume" && (double)entry.Command["Delta"]! > 0), entry => Assert.True(entry.Headphone <= -35));

        // Before the modes it was quieter than an output may come on at: then that is where it comes on.
        await amp.Nudge(-5);
        await amp.Nudge(-5);
        await amp.Run(game); // remembered from here: the headphones at −45
        await amp.Run(music);
        await amp.Nudge(4);
        await amp.Nudge(4);
        Assert.Equal(-37, _sim.Volume[Headphone]);
        await amp.Run(game);
        before = _sim.Since(0).Count;
        await amp.Run(game);
        Assert.Equal(-45, Changes(before).First(entry => Written(entry, "General", "Output Mode") == Headphone).Headphone);
        Assert.Equal(-45, _sim.Volume[Headphone]);
    }

    [Fact]
    public async Task A_level_of_the_last_mode_is_taken_back_and_one_of_a_mode_before_it_is_not()
    {
        var amp = await Connected(); // the speakers at −30
        var loud = new Mode { Name = "Loud", Input = Input.Optical, VolumeDb = -20 };
        var quiet = new Mode { Name = "Quiet", Input = Input.Optical, VolumeDb = -50 };
        await amp.Run(loud);
        await amp.Run(quiet);
        Assert.Equal(-50, _sim.Volume[Rca]);
        var before = _sim.Since(0).Count;
        await amp.Run(quiet); // back: Quiet's level is taken back, as far as the level from before the modes
        Assert.Equal(-30, _sim.Volume[Rca]); // not to the −20 that Loud had made of it
        Assert.All(Changes(before), entry => Assert.True(entry.Rca <= -30));
        Assert.Equal("USB", (string)_sim.Settings["General"]!["Input Mode"]!);

        // A mode set after Quiet has no level of its own to take back, so the level stays as it is heard.
        var desk = new Mode { Name = "Desk", Input = Input.Optical, Led = Switch.Off };
        await amp.Run(quiet);
        await amp.Run(desk);
        Assert.True(amp.State.CanGoBack);
        before = _sim.Since(0).Count;
        await amp.Run(desk);
        Assert.Equal(("USB", "ON"), ((string)_sim.Settings["General"]!["Input Mode"]!, (string)_sim.Settings["UI"]!["LED Mode"]!));
        Assert.Equal(-50, _sim.Volume[Rca]);
        Assert.DoesNotContain(Changes(before), entry => entry.Action == "UpdateVolume");
    }

    [Fact]
    public async Task A_level_that_is_taken_back_is_that_of_the_output_it_was_set_on()
    {
        var amp = await Connected(); // the speakers live at −30, the headphones at −40
        var quiet = new Mode { Name = "Quiet", Input = Input.Optical, VolumeDb = -50 };
        await amp.Run(quiet);
        Assert.Equal(-50, _sim.Volume[Rca]);
        await amp.Select(Output.Headphones); // by hand; Quiet names no output, so it is still in use
        Assert.True(quiet.LeadsBack(amp.State, amp.Limits));

        var before = _sim.Since(0).Count;
        await amp.Run(quiet);
        Assert.Equal("USB", (string)_sim.Settings["General"]!["Input Mode"]!);
        Assert.Equal(-40, _sim.Volume[Headphone]); // it was the speakers that Quiet turned down, not these
        Assert.Equal(-50, _sim.Volume[Rca]); // and they are not live: never turned up
        Assert.DoesNotContain(Changes(before), entry => entry.Action == "UpdateVolume");
    }

    [Fact]
    public async Task Nothing_is_turned_up_above_the_ceiling_on_the_way_back()
    {
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -4; // by the amp's own knob, above the ceiling the app has been given
        var amp = await Connected();
        amp.Limits = new Limits { HeadphonesCeilingDb = -10 };
        var game = new Mode { Name = "Game", Output = Output.Speakers };
        await amp.Run(game);
        var before = _sim.Since(0).Count;
        await amp.Run(game); // the headphones come back
        Assert.Equal(-10, _sim.Volume[Headphone]);
        Assert.All(Changes(before).Where(entry => entry.Action == "UpdateVolume" && (double)entry.Command["Delta"]! > 0), entry => Assert.True(entry.Headphone <= -10));

        // A level of the mode's own is taken back as far as the ceiling.
        await Pause();
        _sim.TurnKnobTo(-4);
        var quiet = new Mode { Name = "Quiet", Input = Input.Optical, VolumeDb = -50 };
        await amp.Run(quiet);
        Assert.Equal(-50, _sim.Volume[Headphone]);
        await amp.Run(quiet);
        Assert.Equal(-10, _sim.Volume[Headphone]);

        // Louder now than before the mode, and both above the ceiling: turned down to where it was, and no further.
        await Pause();
        _sim.TurnKnobTo(-4);
        await amp.Run(quiet);
        await Pause();
        _sim.TurnKnobTo(0);
        await amp.Run(quiet);
        Assert.Equal(-4, _sim.Volume[Headphone]);
    }

    [Fact]
    public async Task A_level_a_mode_turned_up_is_turned_down_first_on_the_way_back()
    {
        var amp = await Connected(); // the speakers at −30
        var loud = new Mode { Name = "Loud", Input = Input.Optical, VolumeDb = -20 };
        await amp.Run(loud);
        Assert.Equal(-20, _sim.Volume[Rca]);
        var before = _sim.Since(0).Count;
        await amp.Run(loud);
        var did = Changes(before);
        Assert.Equal(["UpdateVolume", "Update"], did.Select(entry => entry.Action)); // quieter before anything else
        Assert.Equal(-30, did[1].Rca);
        Assert.Equal((-30.0, "USB"), (_sim.Volume[Rca], (string)_sim.Settings["General"]!["Input Mode"]!));
    }

    [Fact]
    public async Task A_mode_that_is_only_a_level_is_in_use_at_that_level_and_goes_back_up_in_steps_under_the_ceiling()
    {
        var amp = await Connected();
        var quiet = new Mode { Name = "Quiet", VolumeDb = -52 };
        Assert.False(quiet.Matches(amp.State, amp.Limits));

        await amp.Run(quiet);
        Assert.Equal(-52, _sim.Volume[Rca]);
        Assert.True(quiet.Matches(amp.State, amp.Limits) && amp.State.CanGoBack);
        var before = _sim.Since(0).Count;
        await amp.Run(quiet);
        Assert.Equal(-30, _sim.Volume[Rca]);
        Assert.Equal([10.0, 10.0, 2.0], Changes(before).Select(entry => (double)entry.Command["Delta"]!));

        // Turned by hand it is no longer in use: the next press sets it, from a setup of the user's own.
        await amp.Run(quiet);
        await amp.Nudge(4);
        Assert.False(quiet.Matches(amp.State, amp.Limits) || amp.State.CanGoBack);
        await amp.Run(quiet);
        Assert.Equal(-52, _sim.Volume[Rca]);
        // The same when it was the amp's own knob, which the app has not heard of.
        await Pause();
        _sim.TurnKnobTo(-45);
        await amp.Run(quiet);
        Assert.Equal(-52, _sim.Volume[Rca]);
        await amp.Run(quiet);
        Assert.Equal(-45, _sim.Volume[Rca]);
        await amp.Run(quiet);
        amp.Limits = new Limits { SpeakersCeilingDb = -50 }; // the ceiling was lowered while the mode was on
        await amp.Run(quiet);
        Assert.Equal(-50, _sim.Volume[Rca]); // back towards −45, as far as the ceiling lets it
    }

    [Fact]
    public async Task What_was_done_at_the_amp_itself_counts_too_the_app_asks_before_it_decides()
    {
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -25;
        _sim.Profiles.Add(new SimElement.Profile(4, "Late", Rca, false));
        var amp = await Connected();
        var game = new Mode { Name = "Game", Output = Output.Speakers, ProfileId = "3" };
        var other = new Mode { Name = "TV", Input = Input.Optical };

        // The knob was turned since the app last looked: where the headphones come back to is where they really were.
        await Pause();
        _sim.TurnKnobTo(-48);
        await amp.Run(game);
        await amp.Run(game);
        Assert.Equal((Headphone, -48.0), (_sim.Output, _sim.Volume[Headphone]));
        Assert.Equal(-25, _sim.Peak[Headphone]); // never louder than that again
        // Turned up at the amp, too: what the app last saw is not a limit on how they have been set since.
        await Pause();
        _sim.TurnKnobTo(-22);
        await amp.Run(game);
        await amp.Run(game);
        Assert.Equal((Headphone, -22.0), (_sim.Output, _sim.Volume[Headphone]));
        Assert.Equal(-22, _sim.Peak[Headphone]);

        // The speakers' profile was changed in JDS Labs' own app while Game was on. That is a setup made
        // by hand: the next mode goes back to it, and not to what Game had found.
        await amp.Run(game);
        await Pause();
        Activate(4);
        await amp.Run(other);
        Assert.True(amp.State.CanGoBack);
        await amp.Run(other);
        Assert.Equal((Rca, "USB"), (_sim.Output, (string)_sim.Settings["General"]!["Input Mode"]!)); // the speakers are still live
        Assert.Equal(4, _sim.Profiles.Single(profile => profile is { Type: Rca, Active: true }).Id);
    }

    [Fact]
    public async Task What_is_remembered_survives_a_restart()
    {
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Headphones };
        await amp.Run(game);
        Assert.NotNull(_memory.Value.Home);
        await amp.DisposeAsync();

        var again = await Connected();
        Assert.True(game.Matches(again.State) && again.State.CanGoBack);
        await again.Run(new Mode { Name = "Renamed since", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Headphones });
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task A_profile_that_is_gone_stops_the_way_back_before_anything_is_switched_and_nothing_is_forgotten()
    {
        var amp = await Connected();
        var desk = new Mode { Name = "Desk", Input = Input.Optical, ProfileId = "3" };
        await amp.Run(desk);
        _sim.Profiles.RemoveAll(profile => profile.Id == 2); // deleted in JDS Labs' app while the mode was on
        var before = _sim.Since(0).Count;
        await amp.Run(desk);
        Assert.DoesNotContain(_sim.Since(before), entry => entry.Action is "Update" or "UpdateVolume");
        Assert.Equal("The amp said no", Assert.Single(_told).Title);
        Assert.Equal("SPDIF", (string)_sim.Settings["General"]!["Input Mode"]!);
        Assert.True(amp.State.CanGoBack);
    }

    [Fact]
    public async Task A_mode_that_cannot_be_set_leaves_the_row_as_it_is()
    {
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical };
        await amp.Run(game);
        await amp.Run(new Mode { Name = "Gone", Output = Output.Headphones, ProfileId = "42" });
        Assert.Equal("The amp said no", Assert.Single(_told).Title);
        Assert.True(game.Matches(amp.State) && amp.State.CanGoBack);
        await amp.Run(game);
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task On_the_way_back_through_both_outputs_each_gets_its_own_settings_back()
    {
        _sim.Settings["General"]!["Output Mode"] = Headphone;
        _sim.Volume[Headphone] = -44;
        var amp = await Connected();
        var custom = Whole();
        var game = new Mode { Name = "Game", Output = Output.Speakers, Loudness = Switch.On, ProfileId = "3" };
        var night = new Mode { Name = "Night", Output = Output.Headphones, Crossfeed = Switch.On, ProfileId = "1" };
        await amp.Run(game);
        await amp.Run(night);
        Assert.Equal(("ON", "ON"), ((string)_sim.Settings["DSP"]![Rca]!["Loudness"]!["Enabled"]!, (string)_sim.Settings["DSP"]![Headphone]!["Crossfeed"]!["Enabled"]!));

        await amp.Run(night); // the headphones are live as they were before; the speakers' loudness and profile are put back all the same
        Assert.Equal(custom, Whole());
    }

    [Fact]
    public async Task Firmware_that_takes_a_group_at_a_time_gets_input_and_output_set_and_put_back_without_one_undoing_the_other()
    {
        _memory = new VolatileAmpMemory();
        _sim.ResetsSiblings = true;
        _sim.Settings["General"]!["UAC Mode"] = "Set UAC1"; // not the first of its choices, so a careless write would show
        var amp = await Connected();
        await Until(() => _memory.Value.Capabilities is not null);
        Assert.False(_memory.Value.Capabilities!.PartialUpdates);
        var custom = Whole();
        var game = new Mode { Name = "Game", Input = Input.Optical, Output = Output.Headphones };

        await amp.Run(game);
        Assert.Equal(("SPDIF", Headphone, "Set UAC1"), ((string)_sim.Settings["General"]!["Input Mode"]!, _sim.Output, (string)_sim.Settings["General"]!["UAC Mode"]!));
        await amp.Run(game);
        Assert.Equal(custom, Whole());
    }

    // ---- Sync display

    [Fact]
    public async Task Without_sync_display_the_amp_is_not_read_while_nobody_asks()
    {
        var amp = await Connected();
        await Pause();
        var asked = _sim.Since(0).Count;
        _sim.TurnKnobTo(-20);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(asked, _sim.Since(0).Count);
        Assert.Equal(-30, amp.State.VolumeDb); // so the turn is not seen until somebody asks
    }

    [Fact]
    public async Task With_sync_display_a_change_made_on_the_amp_or_in_Core_shows_up_without_anybody_asking()
    {
        var amp = await Connected();
        amp.Follow(TimeSpan.FromMilliseconds(100));
        _sim.TurnKnobTo(-20);
        await Until(() => amp.State.VolumeDb == -20, 1000);
        _sim.PressKnob(); // the front panel switches to the headphones
        await Until(() => amp.State is { Output: Output.Headphones, VolumeDb: -40 }, 1000);
        // JDS Labs Core picks another EQ profile for the headphones.
        for (var i = 0; i < _sim.Profiles.Count; i++)
            if (_sim.Profiles[i].Type == Headphone) _sim.Profiles[i] = _sim.Profiles[i] with { Active = _sim.Profiles[i].Id == 1 };
        await Until(() => amp.State.ActiveProfile == "1", 1000);

        amp.Follow(null);
        await Pause();
        var asked = _sim.Since(0).Count;
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(asked, _sim.Since(0).Count); // stopped: nothing is read any more
    }

    [Fact]
    public async Task Sync_display_keeps_the_port_open_between_reads_and_gives_it_back_once_it_stops()
    {
        var amp = await Connected(Fast with { Device = Fast.Device with { IdleClose = TimeSpan.FromMilliseconds(100) } });
        await Until(() => !_sim.IsOpen);
        var opens = _sim.Opens;
        amp.Follow(TimeSpan.FromMilliseconds(150));
        await Until(() => _sim.IsOpen); // the first read opens it
        var asked = _sim.Since(0).Count;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 700)
        {
            Assert.True(_sim.IsOpen); // through several reads, each followed by more than the idle wait
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(_sim.Since(0).Count > asked);
        Assert.Equal(opens + 1, _sim.Opens); // opened once, not again for every read
        amp.Follow(null);
        await Until(() => !_sim.IsOpen); // after the usual wait it is given back
        Assert.Equal(Link.Connected, amp.State.Link); // which is not losing the amp

        // Following that starts right after a use: the wait that use began does not close the port.
        await amp.Nudge(-1);
        amp.Follow(TimeSpan.FromMilliseconds(150));
        opens = _sim.Opens;
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.True(_sim.IsOpen);
        Assert.Equal(opens, _sim.Opens);
    }

    [Fact]
    public async Task Sync_display_leaves_looking_for_an_amp_that_is_away_to_its_own_pace_and_follows_it_again_once_it_is_back()
    {
        var amp = await Connected(Fast with { Device = Fast.Device with { IdleClose = TimeSpan.FromMilliseconds(100) } });
        amp.Follow(TimeSpan.FromMilliseconds(40));
        _sim.Unplug();
        await Until(() => amp.State.Link == Link.NotFound);
        var tries = _sim.OpenAttempts;
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(tries, _sim.OpenAttempts); // the amp is looked for in the list of ports, not by opening it ten times a second
        _sim.Plug();
        await Until(() => amp.State.Link == Link.Connected);
        var opens = _sim.Opens;
        _sim.TurnKnobTo(-25);
        await Until(() => amp.State.VolumeDb == -25, 1000);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(opens, _sim.Opens); // and the port is held again, not given back after the look that found the amp
    }

    [Fact]
    public async Task Sync_display_does_not_knock_on_the_port_every_round_while_another_program_has_it()
    {
        var amp = await Connected(Fast with { RetryFirst = TimeSpan.FromMilliseconds(300), RetryMax = TimeSpan.FromSeconds(1) });
        amp.Follow(TimeSpan.FromMilliseconds(40));
        _sim.Busy = true; // JDS Labs Core takes the port as soon as it is free
        _sim.Unplug(); // and it is free: the cable was pulled and put back
        _sim.Plug();
        await Until(() => amp.State.Link == Link.Busy);
        var tries = _sim.OpenAttempts;
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.InRange(_sim.OpenAttempts - tries, 0, 2); // looking again keeps its own pace, not one try per round
        _sim.Busy = false; // Core lets go
        await Until(() => amp.State.Link == Link.Connected, 3000);
    }

    // ---- Losing the amp and finding it again

    [Fact]
    public async Task An_amp_switched_on_after_the_computer_is_found_by_itself()
    {
        _sim.Unplug();
        var amp = Amp();
        amp.Start();
        await Until(() => amp.State.Link == Link.NotFound);
        Assert.Equal(0, _sim.Opens); // looking for it only read the list of ports
        _sim.Plug();
        await Until(() => amp.State is { Link: Link.Connected, VolumeDb: -30 });
    }

    [Fact]
    public async Task With_another_program_on_the_port_the_app_says_so_and_recovers_when_that_is_closed()
    {
        _sim.Busy = true;
        var amp = Amp();
        amp.Start();
        await Until(() => amp.State.Link == Link.Busy);
        await amp.SetLoudness(true); // a press meanwhile changes nothing and breaks nothing
        _sim.Busy = false;
        await Until(() => amp.State.Link == Link.Connected);
        Assert.False(amp.State.Loudness);
    }

    [Fact]
    public async Task A_cable_pulled_and_put_back_is_noticed_both_times()
    {
        var amp = await Connected();
        _sim.Unplug();
        await Until(() => amp.State.Link == Link.NotFound);
        await amp.Nudge(-5);
        _sim.Plug();
        await Until(() => amp.State.Link == Link.Connected);
        Assert.Equal(-30, _sim.Volume[Rca]);
        await amp.Nudge(-5);
        Assert.Equal(-35, _sim.Volume[Rca]);
    }

    [Fact]
    public async Task A_hung_amp_does_not_make_a_burst_of_presses_wait_one_after_the_other()
    {
        var amp = await Connected();
        _sim.Silent = true;
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => amp.SetLoudness(true)));
        Assert.True(clock.ElapsedMilliseconds < 3 * Fast.Device.ReplyTimeout.TotalMilliseconds, $"five presses took {clock.ElapsedMilliseconds} ms");
        Assert.Equal(Link.NoReply, amp.State.Link);
    }

    [Fact]
    public async Task The_port_is_given_back_between_uses()
    {
        var amp = await Connected(Fast with { Device = Fast.Device with { IdleClose = TimeSpan.FromMilliseconds(100) } });
        await Until(() => !_sim.IsOpen); // another program could have the amp now
        await amp.Nudge(-2);
        Assert.Equal(-32, _sim.Volume[Rca]);
        await Until(() => !_sim.IsOpen);
        Assert.Equal(Link.Connected, amp.State.Link); // letting go of the port is not losing the amp
    }

    [Fact]
    public async Task An_amp_that_is_shut_down_in_the_middle_of_something_gives_the_port_back_for_good()
    {
        for (var round = 0; round < 6; round++)
        {
            var amp = await Connected();
            // A mode is several commands. The app is quit while they are going out, a little later each time.
            var night = new Mode { Name = "Night", Input = round % 2 == 0 ? Input.Optical : Input.Usb, Output = Output.Headphones, VolumeDb = -60 - round, Loudness = Switch.On };
            var pressing = amp.Run(night);
            await Task.Delay(2 + 6 * round, TestContext.Current.CancellationToken);
            var closing = amp.DisposeAsync();
            // Something that was still on its way from the user interface arrives after that.
            var late = new[] { amp.Refresh(), amp.Nudge(-1), amp.Select(Output.Speakers) };
            await closing;
            Assert.True(pressing.IsCompleted); // the mode was let finish, not cut off between two commands
            Assert.Equal((Headphone, -60.0 - round), (_sim.Output, _sim.Volume[Headphone]));
            Assert.False(_sim.IsOpen);
            await Task.Delay(60, TestContext.Current.CancellationToken);
            Assert.False(_sim.IsOpen); // and nothing has opened the port again behind it
            Assert.Equal((Headphone, -60.0 - round), (_sim.Output, _sim.Volume[Headphone])); // nor done anything
            Assert.DoesNotContain(late, task => task.IsFaulted); // what came too late fails quietly, like anything the amp cannot be reached for
            _sim.Settings["General"]!["Output Mode"] = Rca; // for the next round
        }
    }

    // ---- The self-test

    [Fact]
    public async Task First_contact_tests_how_settings_are_written_leaves_no_trace_and_new_firmware_is_tested_again()
    {
        _memory = new VolatileAmpMemory();
        _sim.Settings["DSP"]![Rca]!["Output Offset"]!["Offset"] = -2;
        var untouched = _sim.Settings.ToJsonString();
        var amp = await Connected();
        await Until(() => _memory.Value.Capabilities is not null);
        Assert.Equal(new Capabilities(), _memory.Value.Capabilities);
        Assert.Equal("2.4.0", _memory.Value.TestedFirmware);
        Assert.Equal(untouched, _sim.Settings.ToJsonString());
        var writes = _sim.Since(0).Count(entry => entry.Action is "Update" or "Audition");

        await Pause();
        await amp.Refresh();
        await Task.Delay(120, TestContext.Current.CancellationToken);
        Assert.Equal(writes, _sim.Since(0).Count(entry => entry.Action is "Update" or "Audition")); // once is enough

        _sim.Firmware = "2.5.0";
        await Pause();
        await amp.Refresh();
        await Until(() => _memory.Value.TestedFirmware == "2.5.0");
        Assert.Equal(untouched, _sim.Settings.ToJsonString());
    }

    [Fact]
    public async Task Firmware_that_resets_what_a_write_leaves_out_gets_whole_groups_and_nothing_is_lost()
    {
        _memory = new VolatileAmpMemory();
        _sim.ResetsSiblings = true;
        _sim.Settings["UI"]!["Screen Timeout"] = "NEVER";
        _sim.Settings["UI"]!["Knob Button"] = "TOGGLE OUTPUT";
        var untouched = _sim.Settings.ToJsonString();
        var amp = await Connected();
        await Until(() => _memory.Value.Capabilities is not null);
        Assert.False(_memory.Value.Capabilities!.PartialUpdates);
        Assert.Equal(untouched, _sim.Settings.ToJsonString()); // what the test disturbed, it put back

        await amp.SetLed(false);
        Assert.Equal("NEVER", (string)_sim.Settings["UI"]!["Screen Timeout"]!); // its neighbours went along as they were
        Assert.Equal("OFF", (string)_sim.Settings["UI"]!["LED Mode"]!);
    }

    [Fact]
    public async Task Firmware_without_audition_is_muted_with_an_ordinary_write()
    {
        _memory = new VolatileAmpMemory();
        _sim.RefusesAudition = true;
        var amp = await Connected();
        await Until(() => _memory.Value.Capabilities is not null);
        Assert.False(_memory.Value.Capabilities!.Audition);
        await amp.SetMuted(true);
        Assert.True(_sim.Muted(Rca));
        Assert.Equal("Update", _sim.Log.Last(entry => entry.Action is "Update" or "Audition" && Written(entry, "DSP", Rca, "Output Offset", "Offset") is not null).Action);
    }

    [Fact]
    public async Task A_read_waits_for_the_amp_and_tells_what_was_changed_on_the_amp_itself()
    {
        // "Just read" is a second here. A reading of the amp is three commands, and on Windows the
        // pauses between them are as long as a tick of the system's timer, whatever was asked for:
        // with the few milliseconds the other tests use, the first of the three would no longer
        // count as just read by the time the last one is in.
        var justRead = TimeSpan.FromSeconds(1);
        var amp = await Connected(Fast with { JustRead = justRead });
        await Task.Delay(justRead + TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
        _sim.PressKnob(); // the amp's own button: the headphones are live now, and nobody was told
        _sim.TurnKnobTo(-52);
        Assert.Equal(Output.Speakers, amp.State.Output);
        var read = await amp.Read();
        Assert.Equal((Output.Headphones, -52d), (read.Output, read.VolumeDb));
        Assert.Equal(read, amp.State);

        // Asked again at once, what was just read is not asked for a second time.
        var asked = _sim.Since(0).Count;
        await amp.Read();
        Assert.Equal(asked, _sim.Since(0).Count);

        // An amp that is away is looked for, and the state says how that went.
        _sim.Unplug();
        await Pause();
        Assert.NotEqual(Link.Connected, (await amp.Read()).Link);
    }

    // ---- What nobody foresaw

    private sealed class MemoryThatCannotBeWritten : IAmpMemory
    {
        public AmpMemory Load() => new();

        public void Save(AmpMemory memory) => throw new InvalidOperationException("the settings cannot be written just now");
    }

    /// <summary>The simulated amp, behind a list of ports that can fail in a way nobody planned for.</summary>
    private sealed class DriverWhoseListFails(ISerialDriver inner) : ISerialDriver
    {
        public bool Fails { get; set; }

        public IReadOnlyList<PortInfo> List() => Fails ? throw new InvalidOperationException("the list of ports cannot be had just now") : inner.List();

        public Task<ISerialLine> Open(string path, int baudRate) => inner.Open(path, baudRate);
    }

    [Fact]
    public async Task A_read_that_goes_wrong_unforeseen_still_answers_whoever_waits_and_is_told()
    {
        var driver = new DriverWhoseListFails(_sim);
        var amp = new ElementAmp(driver, _memory, Fast with { Device = Fast.Device with { IdleClose = TimeSpan.FromMilliseconds(60) } }, line => { lock (_log) _log.Add(line); });
        amp.Noticed += notice => { lock (_told) _told.Add(notice); };
        _amps.Add(amp);
        amp.Start();
        await Until(() => amp.State is { Link: Link.Connected, VolumeDb: not null, Profiles.Count: > 0 });
        await Until(() => !_sim.IsOpen); // the port has been given back, so a read has to find it again
        await Pause();

        driver.Fails = true;
        var read = await amp.Read(); // no exception for whoever asked
        Assert.Equal(amp.State, read);
        lock (_told)
        {
            var notice = Assert.Single(_told);
            Assert.True(notice.IsFailure);
            Assert.Contains("the list of ports cannot be had just now", notice.Text);
        }
        lock (_log) Assert.Contains(_log, line => line.StartsWith("reading the amp") && line.Contains("InvalidOperationException") && line.Contains("   at "));

        // And the next read is a read like any other.
        driver.Fails = false;
        _sim.PressKnob();
        await Pause();
        Assert.Equal(Output.Headphones, (await amp.Read()).Output);
    }

    [Fact]
    public async Task What_goes_wrong_unforeseen_while_nobody_waits_is_logged_in_full_and_told()
    {
        // The self-test runs by itself after the first contact and then puts what it found on record.
        var amp = new ElementAmp(_sim, new MemoryThatCannotBeWritten(), Fast, line => { lock (_log) _log.Add(line); });
        amp.Noticed += notice => { lock (_told) _told.Add(notice); };
        _amps.Add(amp);
        amp.Start();
        await Until(() => { lock (_told) return _told.Count > 0; });
        lock (_told)
        {
            var notice = Assert.Single(_told);
            Assert.True(notice.IsFailure);
            Assert.Contains("the settings cannot be written just now", notice.Text);
            Assert.Contains("amp.log", notice.Text);
        }
        lock (_log) Assert.Contains(_log, line => line.Contains("InvalidOperationException") && line.Contains("   at ")); // what it was and where

        // And the amp is still there to be used.
        await Until(() => amp.State is { Link: Link.Connected, VolumeDb: not null });
        await amp.Nudge(-2);
        Assert.Equal(-32, _sim.Volume[Rca]);
    }
}
