using System.Diagnostics;
using System.Text.Json.Nodes;
using ElementIV.Serial;
using ElementIV.Tests.Sim;
using Xunit;

namespace ElementIV.Tests;

/// <summary>The protocol, against the simulated amp: the situations the plugin's own tests put its protocol code in.</summary>
public sealed class ElementDeviceTests : IDisposable
{
    private static readonly DeviceTimings Fast = new()
    {
        CommandSpacing = TimeSpan.FromMilliseconds(5), ReplyTimeout = TimeSpan.FromMilliseconds(250), IdleClose = TimeSpan.Zero,
        FlushWait = TimeSpan.FromMilliseconds(30), SignalSettle = TimeSpan.FromMilliseconds(1),
        DriverTimeout = TimeSpan.FromMilliseconds(250), OpenTimeout = TimeSpan.FromMilliseconds(600),
    };

    private readonly SimElement _sim = new();
    private readonly AmpLoop _loop = new();
    private readonly List<string> _log = [];

    public void Dispose() => _loop.Dispose();

    private ElementDevice Device(DeviceTimings? timings = null) => new(_sim, _loop, timings ?? Fast, line => { lock (_log) _log.Add(line); });

    private Task<T> On<T>(Func<Task<T>> work) => _loop.Run(work);

    private Task On(Func<Task> work) => _loop.Run(work);

    private static async Task<Fault> FaultOf(Task work) => (await Assert.ThrowsAsync<DeviceException>(() => work)).Fault;

    [Fact]
    public async Task It_finds_the_amp_among_the_ports_and_reads_a_level()
    {
        var device = Device();
        _sim.Volume[SimElement.Headphone] = -21.5;
        Assert.Equal(-21.5, await On(() => device.GetVolume("Headphone")));
        Assert.Equal("COM7", device.PortPath); // not the Intel port that is also there
        Assert.Equal(1, device.Connections);
    }

    [Fact]
    public async Task A_command_goes_out_with_the_product_first_and_its_id_last()
    {
        var device = Device();
        await On(() => device.UpdateVolume("RCA", -2.5));
        var sent = _sim.Log[^1].Command.ToJsonString();
        Assert.Equal("""{"Product":"JDS Labs Element IV","Action":"UpdateVolume","OutputMode":"RCA","Delta":-2.5,"CommID":"ew-1"}""", sent);
    }

    [Fact]
    public async Task Steps_are_whole_half_decibels_and_at_most_ten()
    {
        var device = Device();
        Assert.Equal(-36.5, await On(() => device.UpdateVolume("Headphone", 3.7))); // 3.5, towards zero
        Assert.Equal(-46.5, await On(() => device.UpdateVolume("Headphone", -25)));
        Assert.Equal(-46.5, await On(() => device.UpdateVolume("Headphone", 0.3))); // nothing to send: it asks for the level instead
        Assert.Equal(2, _sim.CountOf("UpdateVolume"));
    }

    [Fact]
    public async Task Commands_asked_for_at_once_go_out_one_at_a_time_and_a_set_time_apart()
    {
        var device = Device(Fast with { CommandSpacing = TimeSpan.FromMilliseconds(60) });
        var clock = Stopwatch.StartNew();
        var levels = await On(async () => await Task.WhenAll(
            device.UpdateVolume("Headphone", 1), device.UpdateVolume("Headphone", 1), device.GetVolume("RCA"), device.UpdateVolume("Headphone", 1)));
        Assert.Equal([-39, -38, -30, -37], levels); // each got the answer to its own command
        Assert.True(clock.ElapsedMilliseconds >= 170, $"three pauses of 60 ms, took {clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task A_level_is_walked_to_in_steps_and_stops_at_the_ceiling_and_the_floor()
    {
        var device = Device();
        var seen = new List<double>();
        Assert.Equal(-12, await On(() => device.SetVolume("Headphone", -12, ceiling: 0, onStep: seen.Add)));
        Assert.Equal([-40, -30, -20, -12], seen);
        Assert.Equal(-5, await On(() => device.SetVolume("Headphone", 9, ceiling: -5))); // asked for more than the ceiling allows
        Assert.Equal(-127.5, await On(() => device.SetVolume("Headphone", -500, ceiling: 0)));
        Assert.Equal(-5, _sim.Peak[SimElement.Headphone]);
    }

    [Fact]
    public async Task Profiles_are_listed_and_one_can_be_made_active()
    {
        var device = Device();
        var before = await On(device.ListProfiles);
        Assert.Equal(["DCA E3 Harman", "Aune AR9000", "MR5 room", "Flat"], before.Select(profile => (string?)profile["Name"]));
        await On(() => device.ActivateProfile(1));
        Assert.True(_sim.Profiles[1].Active);
        Assert.False(_sim.Profiles[0].Active);
        Assert.True(_sim.Profiles[2].Active); // the speakers keep theirs
    }

    [Fact]
    public async Task What_the_amp_refuses_is_an_error_that_says_so()
    {
        var device = Device();
        var problem = await Assert.ThrowsAsync<DeviceException>(() => On(() => device.ActivateProfile(42)));
        Assert.Equal(Fault.Rejected, problem.Fault);
        Assert.Contains("No such profile", problem.Message);
        Assert.False(problem.IsLink); // the amp is there; it said no
    }

    [Fact]
    public async Task A_lost_reply_is_a_timeout_and_the_next_command_works()
    {
        var device = Device();
        await On(() => device.GetVolume("Headphone"));
        _sim.DropReplies = 1;
        Assert.Equal(Fault.Timeout, await FaultOf(On(() => device.GetVolume("Headphone"))));
        Assert.Equal(-40, await On(() => device.GetVolume("Headphone")));
        Assert.Equal(2, device.Connections); // silence from an amp that had answered: a new connection for the next command
    }

    [Fact]
    public async Task Settings_are_written_with_the_names_the_firmware_takes_and_replies_spread_over_lines_are_read()
    {
        var device = Device();
        await On(() => device.ApplySettings(new JsonObject { ["UI"] = new JsonObject { ["LED Mode"] = "OFF" } }));
        await On(() => device.ApplySettings(new JsonObject { ["DAC"] = new JsonObject { ["DAC Filter"] = "MIN PHASE" } }, audition: true));
        Assert.Equal(["Update", "Audition"], _sim.Log.Select(entry => entry.Action));
        Assert.Equal("""{"Product":"JDS Labs Element IV","Format Output":true,"Action":"Update","Configuration":{"UI":{"LED Mode":"OFF"}},"CommID":"ew-1"}""", _sim.Log[0].Command.ToJsonString());
        var described = await On(device.Describe); // "Format Output" was set: this reply comes indented, over many lines
        Assert.Equal("OFF", Tree.Text(described["Configuration"], Tree.LedMode));
        Assert.Equal("MIN PHASE", Tree.Text(described["Configuration"], Tree.DacFilter));
        Assert.Equal("2.4.0", (string?)described["Firmware"]);
    }

    [Fact]
    public async Task The_port_is_given_back_when_idle_and_taken_again_when_needed()
    {
        var device = Device(Fast with { IdleClose = TimeSpan.FromMilliseconds(80) });
        await On(() => device.GetVolume("Headphone"));
        Assert.True(_sim.IsOpen);
        await Task.Delay(250, TestContext.Current.CancellationToken);
        Assert.False(_sim.IsOpen); // another program could have it now
        Assert.Equal(-40, await On(() => device.GetVolume("Headphone")));
        Assert.Equal(2, _sim.Opens);
    }

    [Fact]
    public async Task A_port_another_program_has_is_busy_and_a_port_that_is_not_there_is_not_found()
    {
        var device = Device();
        _sim.Busy = true;
        var busy = await Assert.ThrowsAsync<DeviceException>(() => On(() => device.GetVolume("Headphone")));
        Assert.Equal(Fault.PortBusy, busy.Fault);
        Assert.Contains("JDS Labs Core", busy.Message);
        _sim.Busy = false;
        Assert.Equal(-40, await On(() => device.GetVolume("Headphone")));

        await On(async () => device.Port = "COM9"); // the user's choice is taken at its word
        Assert.Equal(Fault.PortNotFound, await FaultOf(On(() => device.GetVolume("Headphone"))));
        await On(async () => device.Port = "auto");
        _sim.Unplug();
        Assert.Equal(Fault.NotFound, await FaultOf(On(() => device.GetVolume("Headphone"))));
        Assert.False(await On(async () => device.Present()));
    }

    [Fact]
    public async Task What_an_earlier_session_left_in_the_amps_buffer_does_not_derail_the_first_command()
    {
        _sim.Rx = """{"Product":"JDS Labs Element IV","Action":"UpdateVolume","OutputMode":"Headphone","Delta":10,"CommID":"old-7"}""" + "{\"Product\":\"JDS La"; // one whole command never terminated, and the start of another
        var device = Device();
        Assert.Equal(-30, await On(() => device.GetVolume("RCA")));
        // The whole one ran when the buffer was emptied on opening. That cannot be prevented: it was already in the amp.
        Assert.Equal(1, _sim.CountOf("UpdateVolume"));
        Assert.Equal(1, _sim.CountOf("GetVolume"));
        // And the first command got its own answer straight away: the leftovers were gone before it was sent.
        lock (_log) Assert.DoesNotContain(_log, line => line.Contains("the reply was for an earlier command"));
    }

    [Fact]
    public async Task A_step_that_got_stuck_behind_a_leftover_runs_exactly_once()
    {
        var device = Device();
        await On(() => device.GetVolume("Headphone"));
        // A whole command without its terminator lands in the amp's buffer in front of ours (in real
        // life: bytes of a session that was cut off). Our terminator makes the amp answer that one.
        _sim.Rx = """{"Product":"JDS Labs Element IV","Action":"GetVolume","OutputMode":"RCA","CommID":"old-1"}""";
        Assert.Equal(-37, await On(() => device.UpdateVolume("Headphone", 3)));
        Assert.Equal(-37, _sim.Volume[SimElement.Headphone]); // not −34: it was not sent a second time
        Assert.Equal(1, _sim.CountOf("UpdateVolume"));
        lock (_log) Assert.Contains(_log, line => line.Contains("emptying the amp's buffer"));
    }

    [Fact]
    public async Task A_garbled_answer_is_asked_for_again_but_a_volume_step_is_not_repeated()
    {
        var device = Device();
        await On(() => device.GetVolume("Headphone"));
        _sim.TruncateReplies = 1;
        var described = await On(device.Describe); // asking again does no harm
        Assert.NotNull(described["Configuration"]);
        Assert.Equal(2, _sim.CountOf("Describe"));

        _sim.TruncateReplies = 1;
        Assert.Equal(Fault.BadReply, await FaultOf(On(() => device.UpdateVolume("Headphone", 2))));
        Assert.Equal(1, _sim.CountOf("UpdateVolume")); // it ran; whoever asked has to look at the level
        Assert.Equal(-38, _sim.Volume[SimElement.Headphone]);
    }

    [Fact]
    public async Task A_cable_pulled_while_a_command_waits_ends_the_wait_and_the_amp_is_found_again_later()
    {
        var device = Device(Fast with { ReplyTimeout = TimeSpan.FromSeconds(5) });
        var disconnected = 0;
        device.Disconnected += () => disconnected++;
        await On(() => device.GetVolume("Headphone"));
        _sim.Silent = true;
        var waiting = On(() => device.UpdateVolume("Headphone", 2));
        await Task.Delay(60, TestContext.Current.CancellationToken);
        _sim.Unplug();
        Assert.Equal(Fault.Closed, await FaultOf(waiting)); // at once, not after five seconds
        Assert.Equal(1, disconnected);

        (_sim.Silent, _) = (false, 0);
        _sim.Plug();
        Assert.Equal(-40, await On(() => device.GetVolume("Headphone")));
    }

    [Fact]
    public async Task A_reply_without_a_level_is_never_taken_for_one()
    {
        var device = Device();
        _sim.Volume[SimElement.Headphone] = double.NaN; // written as text the amp would never send; the point is what is made of it
        var problem = await Record.ExceptionAsync(() => On(() => device.GetVolume("Headphone")));
        Assert.NotNull(problem);
    }
}

public class SerialUnitTests
{
    [Fact]
    public void Replies_are_cut_out_of_the_stream_whatever_pieces_they_come_in()
    {
        var seen = new List<string>();
        var errors = new List<string>();
        var framer = new JsonFramer(reply => seen.Add(reply.ToJsonString()), (why, _) => errors.Add(why));
        framer.Push("\r\n{\"a\":1}\0{\"b\":{\"c\":\"}{\\\"\"");
        framer.Push("}}\n\n{\"d\"");
        framer.Push(":[1,2]}\0");
        Assert.Equal(["{\"a\":1}", "{\"b\":{\"c\":\"}{\\u0022\"}}", "{\"d\":[1,2]}"], seen);
        Assert.Empty(errors);

        framer.Push("{\"cut\":tr\0{\"next\":true}\0"); // a NUL inside an object: the reply was cut short, and the next one still counts
        Assert.Equal("{\"next\":true}", seen[^1]);
        Assert.Equal(["the reply was cut short"], errors);

        framer.Push("{\"bad\": nonsense}");
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void A_number_is_the_same_number_however_it_is_written_or_held()
    {
        Assert.Equal(-3, Tree.AsNumber(JsonValue.Create(-3))); // made here, held as an int
        Assert.Equal(-127.5, Tree.AsNumber(JsonValue.Create(-127.5))); // made here, held as a double
        Assert.Equal(-127.5, Tree.AsNumber(JsonNode.Parse("-127.50"))); // from the amp, held as the text it arrived in
        Assert.Equal(10, Tree.AsNumber(JsonNode.Parse("1e1")));
        Assert.Equal(-4.5, Tree.AsNumber(JsonValue.Create("-4.5"))); // a number sent as text
        Assert.Null(Tree.AsNumber(JsonValue.Create("ON")));
        Assert.Null(Tree.AsNumber(JsonValue.Create(true)));
        Assert.Null(Tree.AsNumber(null));

        Assert.True(Tree.Same(JsonNode.Parse("0.0"), JsonValue.Create(0)));
        Assert.True(Tree.Same(JsonNode.Parse("-127.50"), JsonValue.Create(-127.5)));
        Assert.False(Tree.Same(JsonNode.Parse("-3"), JsonValue.Create(-3.5)));
        Assert.True(Tree.Same(JsonValue.Create("ON"), JsonNode.Parse("\"ON\"")));
        Assert.False(Tree.Same(JsonValue.Create("ON"), JsonValue.Create("OFF")));
    }

    [Fact]
    public void The_amp_is_told_from_other_serial_ports()
    {
        Assert.Equal(3, new PortInfo("COM7", "USB Serial Device (COM7)", "Microsoft", "152A", "8A01").Score);
        Assert.Equal(3, new PortInfo("COM8", "USB Serial Device (COM8)", PnpId: @"USB\VID_20B1&PID_0008\000").Score);
        Assert.Equal(2, new PortInfo("COM9", "JDS Labs Element IV").Score);
        Assert.Equal(0, new PortInfo("COM3", "Intel(R) Active Management Technology - SOL (COM3)", "Intel", "8086", "7ae3").Score);
    }

    [Fact]
    public void Why_a_port_did_not_open_is_told_from_what_the_system_says()
    {
        Assert.Equal(Fault.PortBusy, ElementDevice.ClassifyOpenError(new UnauthorizedAccessException("Access to the path 'COM7' is denied."), "COM7").Fault);
        Assert.Equal(Fault.PortBusy, ElementDevice.ClassifyOpenError(new IOException("Opening COM7: Access denied"), "COM7").Fault);
        Assert.Equal(Fault.PortNotFound, ElementDevice.ClassifyOpenError(new FileNotFoundException("Could not find file 'COM9'."), "COM9").Fault);
        Assert.Equal(Fault.PortNotFound, ElementDevice.ClassifyOpenError(new IOException("The port 'COM9' does not exist."), "COM9").Fault);
        Assert.Equal(Fault.OpenFailed, ElementDevice.ClassifyOpenError(new IOException("A device attached to the system is not functioning."), "COM7").Fault);
    }

    [Fact]
    public void Settings_are_read_from_the_tree_and_patches_are_built_for_it()
    {
        var tree = JsonNode.Parse("""
            { "General": { "Output Mode": { "Elements": ["RCA", "Headphone"], "Current": "RCA" }, "Input Mode": { "Elements": ["USB", "SPDIF"], "Current": "USB" } },
              "DSP": { "RCA": { "Output Offset": { "Offset": { "Min": -127.5, "Max": 0, "Current": -3 } },
                               "Loudness": { "Enabled": { "Elements": ["OFF", "ON"], "Current": "ON" }, "ReferenceLevel": { "Min": -40, "Max": 0, "Current": -20 } } } } }
            """)!;
        Assert.Equal("RCA", Tree.Text(tree, Tree.OutputMode));
        Assert.Equal(-3, Tree.Number(tree, Tree.OutputOffset("RCA")));
        Assert.Null(Tree.Text(tree, Tree.LedMode)); // this firmware has no such setting
        Assert.Null(Tree.Number(tree, Tree.OutputOffset("Headphone")));

        var bare = new Capabilities();
        Assert.Equal("""{"General":{"Output Mode":"Headphone"}}""", Tree.Patch(tree, Tree.OutputMode, "Headphone", bare).ToJsonString());
        Assert.Equal("""{"DSP":{"RCA":{"Output Offset":{"Offset":-127.5}}}}""", Tree.Patch(tree, Tree.OutputOffset("RCA"), -127.5, bare).ToJsonString());
        Assert.Equal("""{"General":{"Output Mode":{"Current":"Headphone"}}}""", Tree.Patch(tree, Tree.OutputMode, "Headphone", bare with { ValueForm = ValueForm.Current }).ToJsonString());

        // For firmware that resets what a patch leaves out, the neighbours go along as they are.
        var careful = bare with { PartialUpdates = false };
        Assert.Equal("""{"General":{"Output Mode":"Headphone","Input Mode":"USB"}}""", Tree.Patch(tree, Tree.OutputMode, "Headphone", careful).ToJsonString());
        Assert.Equal("""{"DSP":{"RCA":{"Loudness":{"Enabled":"OFF","ReferenceLevel":-20}}}}""", Tree.Patch(tree, Tree.Loudness("RCA"), "OFF", careful).ToJsonString());
    }
}
