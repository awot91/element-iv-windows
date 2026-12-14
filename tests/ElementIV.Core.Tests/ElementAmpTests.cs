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
        Assert.Equal(("Switched to headphones", "Their volume was lowered to −40.0 dB before the switch."), (notice.Title, notice.Text));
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
