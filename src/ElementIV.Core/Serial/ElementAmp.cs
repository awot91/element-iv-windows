using System.Text.Json.Nodes;

namespace ElementIV.Serial;

/// <summary>How long readings count, how the amp is looked for again, and how fast the level rises. The tests shrink these.</summary>
public sealed record AmpTimings
{
    public DeviceTimings Device { get; init; } = new();
    /// <summary>How long a reading counts as current. After that somebody may have used the knob on the amp.</summary>
    public TimeSpan Fresh { get; init; } = TimeSpan.FromMilliseconds(2500);
    /// <summary>The same for a level that decides how far to turn up before a switch: only what was read in this very operation.</summary>
    public TimeSpan JustRead { get; init; } = TimeSpan.FromMilliseconds(600);
    public TimeSpan RetryFirst { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>While the amp is not on the bus, looking again only reads the list of ports.</summary>
    public TimeSpan RetryGoneMax { get; init; } = TimeSpan.FromSeconds(8);
    /// <summary>While the port is busy or silent, looking again opens it, which another program may be using.</summary>
    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>How far one command raises the level on its way up. With a command every 200 ms, 2 dB is 10 dB a second.</summary>
    public double RiseStepDb { get; init; } = 2;
    /// <summary>How long after the first contact the self-test starts: once the first readings have been shown.</summary>
    public TimeSpan SelfTestDelay { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>How long a port that closed by itself may stay away before the amp counts as gone.</summary>
    public TimeSpan DisconnectGrace { get; init; } = TimeSpan.FromMilliseconds(800);
}

/// <summary>
/// The Element IV behind <see cref="IAmp"/>. What is known about the amp is always a reading with
/// an age, because the amp answers questions and never reports a change by itself. Three rules
/// follow, as in the Stream Deck plugin this is a port of:
///   - whoever acts on a reading says how old it may be;
///   - what takes several commands runs one after the other, through one queue;
///   - a volume step is relative, so it runs exactly once: when its answer is lost, the level
///     itself tells whether the amp had heard it.
/// Everything here runs on the <see cref="AmpLoop"/>; the public methods can be called from anywhere.
/// </summary>
public sealed class ElementAmp : IAmp
{
    private const string Headphone = ElementDevice.Headphone, Rca = ElementDevice.Rca;

    private readonly AmpLoop _loop = new();
    private readonly ElementDevice _device;
    private readonly AmpTimings _timings;
    private readonly IAmpMemory _store;
    private readonly Action<string> _log;
    private AmpMemory _memory;
    private Capabilities _caps;
    private volatile AmpState _state = new();
    private volatile Limits _limits = new();

    // The readings, and when each was taken.
    private JsonNode? _tree;
    private long _treeAt;
    private Task<JsonNode>? _treeInFlight;
    private string? _firmware, _output;
    private readonly Dictionary<string, double?> _volume = new() { [Headphone] = null, [Rca] = null };
    private readonly Dictionary<string, long> _volumeAt = new() { [Headphone] = 0, [Rca] = 0 };
    private IReadOnlyList<JsonObject> _profiles = [];
    private long _profilesAt;
    private DeviceException? _error; // why the amp cannot be reached right now

    private Task _tail = Task.CompletedTask; // the end of the queue
    private long _operatedAt, _operationFailedAt = long.MinValue / 2, _answers;
    private DateTimeOffset? _answeredAt; // for "updated a minute ago": a clock that people read
    private int _attempt, _retryRound, _refreshRound, _followRound;
    private TimeSpan? _follow; // Sync display: how often the amp is read while somebody looks at the app
    private TimeSpan _refreshMaxAge = TimeSpan.MaxValue;
    private bool _testing, _disposed;
    private readonly HashSet<string> _told = [];

    // What has been turned and not yet applied: so many decibels, or all the way to a level.
    private double _wantDelta;
    private double? _wantTarget;
    private bool _driving;
    private string? _turnOutput;
    private long _turnAt = long.MinValue / 2;
    private int _misses;

    public ElementAmp(ISerialDriver driver, IAmpMemory memory, AmpTimings? timings = null, Action<string>? log = null)
    {
        (_timings, _store, _log) = (timings ?? new AmpTimings(), memory, log ?? (_ => { }));
        _memory = memory.Load();
        _caps = _memory.Capabilities ?? new Capabilities();
        _device = new ElementDevice(driver, _loop, _timings.Device, _log);
        _device.Answered += OnAnswered;
        _device.Disconnected += OnDisconnected;
        _device.OpenChanged += () => _loop.Post(Publish); // "connected" or "updated just now"
    }

    public AmpState State => _state;

    public Limits Limits
    {
        get => _limits;
        set => _limits = value;
    }

    /// <summary>For a port chosen by hand; "auto" finds the amp by itself.</summary>
    public string Port
    {
        set => _loop.Post(() => _device.Port = value);
    }

    public event Action<AmpState>? Changed;

    public event Action<Notice>? Noticed;

    /// <summary>Milliseconds on a clock that only goes forwards and is fine enough to tell two commands apart.</summary>
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;

    private string Live => _output ?? Headphone;

    // ---- IAmp -----------------------------------------------------------------------------

    public void Start() => _loop.Post(() => RefreshSoon(TimeSpan.Zero));

    public Task Refresh() => _loop.Run(async () =>
    {
        // Looking again is also what somebody asks for while the amp is away.
        if (_error is not null) await Retry();
        else RefreshSoon(_timings.Fresh);
    });

    public void Follow(TimeSpan? every) => _loop.Post(() =>
    {
        if (every == _follow || _disposed) return;
        _follow = every;
        var round = ++_followRound;
        _device.Hold(every is not null);
        _log(every is { } interval ? $"sync display: reading the amp every {interval.TotalSeconds:0.##} s" : "sync display: off");
        if (every is { } each) _ = Unattended("following the amp", () => FollowEvery(each, round));
    });

    /// <summary>
    /// Sync display. A round reads what is older than half the interval, so what was read a moment
    /// ago for the user is not read twice. It leaves the amp alone while the amp cannot be reached:
    /// looking for it again has a pace of its own (<see cref="ScheduleRetry"/>).
    /// </summary>
    private async Task FollowEvery(TimeSpan every, int round)
    {
        while (true)
        {
            await Task.Delay(every);
            if (round != _followRound || _disposed) return;
            if (_error is not null) continue;
            try { await RefreshNow(every / 2); }
            catch (DeviceException) { } // Failed has been told, and looks for the amp again
        }
    }

    public Task<AmpState> Read() => _loop.Run(async () =>
    {
        // Whoever waits for this gets the state whatever happens: it says when the amp is away.
        await Unattended("reading the amp", () => _error is not null ? Retry() : RefreshNow(_timings.JustRead));
        return State;
    });

    public Task Nudge(double deltaDb) => _loop.Run(() =>
    {
        if (_error is not null || !double.IsFinite(deltaDb) || deltaDb == 0) return Task.CompletedTask; // turns are not saved up for an amp that is away
        _wantTarget = null;
        if (deltaDb < 0 && _wantDelta > 0) _wantDelta = 0; // a turn down ends a rise at once
        // Upward turns add up, but never to more than the lead above what is heard.
        _wantDelta = deltaDb > 0 ? Math.Min(_wantDelta + deltaDb, Volume.MaxLeadDb) : _wantDelta + deltaDb;
        // While the level is known for certain, turning past the end is not saved up either: the first turn back has to be heard.
        if (_volume[Live] is { } level && Now - _turnAt < _timings.Fresh.TotalMilliseconds)
            _wantDelta = Volume.Preview(level, _wantDelta, _limits.CeilingOf(ToOutput(Live))) - level;
        Publish(); // where it is heading
        return Drive();
    });

    public Task MoveTo(double targetDb) => _loop.Run(() =>
    {
        if (_error is not null || !double.IsFinite(targetDb)) return Task.CompletedTask;
        _wantDelta = 0;
        _wantTarget = Math.Max(Volume.MinDb, Volume.RoundHalf(targetDb));
        Publish();
        return Drive();
    });

    public Task Hold() => _loop.Run(() =>
    {
        if (_wantTarget is { } target && (_volume[Live] is not { } level || target > level)) _wantTarget = null; // on its way down it may finish
        if (_wantDelta > 0) _wantDelta = 0;
        Publish();
        return Task.CompletedTask;
    });

    public Task SetMuted(bool muted) => Change("Mute", output => Tree.OutputOffset(output), temporary: true,
        target: (current, output) =>
        {
            var offset = Tree.AsNumber(current) ?? 0;
            if (muted) return IsMuteOffset(offset) ? offset : Volume.MuteOffsetDb;
            if (!IsMuteOffset(offset)) return offset;
            return _memory.OffsetBeforeMute(output) is { } before && double.IsFinite(before) && !IsMuteOffset(before) ? before : 0;
        },
        // Before it is overwritten, and on disk before the amp hears of it: after a restart
        // while muted, guessing "0 dB" could come back louder than the user ever had it.
        before: (current, next, output) =>
        {
            if (IsMuteOffset(Tree.AsNumber(next)) && Tree.AsNumber(current) is { } offset) Remember(_memory.WithOffsetBeforeMute(output, offset));
            return Task.CompletedTask;
        });

    public Task Select(Output output)
    {
        var to = ToName(output);
        var cap = _limits.StartOf(output);
        double? lowered = null;
        return Change("Output", _ => Tree.OutputMode, target: (_, _) => to,
            before: async (_, _, _) => lowered = await LowerBeforeSwitch(to, cap),
            after: () =>
            {
                if (lowered is { } from && cap is { } now) Noticed?.Invoke(Notice.TurnedDown(output, from, now));
            });
    }

    public Task Select(Input input) => Change("Input", _ => Tree.InputMode, target: (_, _) => input == Input.Optical ? "SPDIF" : "USB");

    public Task SetLoudness(bool on) => Change("Loudness", Tree.Loudness, target: (_, _) => on ? "ON" : "OFF");

    public Task SetCrossfeed(bool on) => Change("Crossfeed", Tree.Crossfeed, target: (_, _) => on ? "ON" : "OFF");

    public Task SetLed(bool on) => Change("LED", _ => Tree.LedMode, target: (current, _) => LedTarget(current, on), before: RememberLedMode);

    public Task Select(DacFilter filter) => Change("DAC filter", _ => Tree.DacFilter, target: (_, _) => filter switch
    {
        DacFilter.Slow => "SLOW ROLLOFF",
        DacFilter.MinimumPhase => "MIN PHASE",
        _ => "FAST ROLLOFF",
    });

    public Task ActivateProfile(string id) => _loop.Run(() => Attempt("EQ profile", () => Operate(async () =>
    {
        if (!long.TryParse(id, out var number)) throw new DeviceException($"\"{id}\" is not an EQ profile.", Fault.Refused);
        await _device.ActivateProfile(number);
        await ReadProfiles();
        await ReadTree(); // a profile can bring its own loudness, crossfeed and offset
    })));

    /// <summary>
    /// What a press of a mode does. It sets the mode. Or, when the mode is in use already, a press
    /// would find nothing to set, and it is remembered how the amp was set before modes were
    /// picked, it goes back to that (<see cref="Mode.LeadsBack"/>).
    /// </summary>
    public Task Run(Mode mode) => _loop.Run(() => Attempt("Mode", () => Operate(async () =>
    {
        if (mode.IsEmpty) throw new DeviceException("Nothing is chosen for this mode.", Fault.Refused);
        if (mode.ProfileId is { } text && !long.TryParse(text, out _)) throw new DeviceException($"\"{text}\" is not an EQ profile.", Fault.Refused);
        var tree = await ReadTree(_timings.Fresh);
        // Whether the mode is in use, and whether anything has been set by hand since the last
        // mode, is asked of the amp and not of what was last shown.
        var home = _memory.Home;
        if (mode.ProfileId is not null || home is { Via.ProfileId: not null }) await ReadProfiles(_timings.Fresh);
        // The level counts for a mode that is nothing else, and for whether a mode with one has anything left to set.
        if (mode.VolumeDb is not null || home is { Via.SetsOnlyALevel: true }) await ReadVolume(Live, _timings.Fresh);
        var going = home is not null && home.IsAlive(State, _limits);
        if (going && mode.LeadsBack(State with { BackFrom = home!.Via }, _limits))
        {
            await GoHome(tree, home!);
            Remember(_memory with { Home = null });
        }
        else
        {
            // What a row of modes changes is added up; a mode pressed from anywhere else starts afresh.
            var next = await Set(mode, tree, going ? home! : new Home());
            Remember(_memory with { Home = next.IsEmpty ? null : next });
        }
        Publish();
    })));

    /// <summary>Sets a mode, and adds to <paramref name="home"/> what that changed, for the way back.</summary>
    private async Task<Home> Set(Mode mode, JsonNode tree, Home home)
    {
        var from = Live;
        var to = mode.Output is { } wanted ? ToName(wanted) : from;
        var switches = new List<(IReadOnlyList<string> Path, Func<JsonNode, JsonNode> Target, Func<JsonNode, JsonNode, string, Task>? Before)>();
        if (mode.Loudness != Switch.Leave) switches.Add((Tree.Loudness(to), _ => mode.Loudness == Switch.On ? "ON" : "OFF", null));
        if (mode.Crossfeed != Switch.Leave) switches.Add((Tree.Crossfeed(to), _ => mode.Crossfeed == Switch.On ? "ON" : "OFF", null));
        if (mode.Led != Switch.Leave) switches.Add((Tree.LedMode, current => LedTarget(current, mode.Led == Switch.On), RememberLedMode));
        foreach (var part in switches) Located(tree, part.Path); // a firmware without one of them: stop before anything is switched
        var ceiling = _limits.CeilingOf(ToOutput(to));
        double? target = mode.VolumeDb is { } level ? Math.Min(Volume.RoundHalf(level), ceiling) : null;
        var cap = target ?? (to == from ? null : _limits.StartOf(ToOutput(to)));

        // How things are now, for the way back. The output we are going to is asked how loud it is
        // if it may be turned down; the one we are leaving, because that is where it comes back to.
        double? loud = cap is null ? null : await ReadVolume(to);
        if (to != from) await ReadVolume(from, _timings.Fresh);
        var before = Snapshot(tree);

        // Quieter first, on the output we are going to, before it can be heard. Then the EQ: the
        // one step that can be refused (a profile deleted in JDS Labs' app), so it comes before
        // anything is switched. Output after that, and louder last.
        var lowered = await LowerBeforeSwitch(to, cap, loud);
        if (mode.ProfileId is { } profile) await _device.ActivateProfile(long.Parse(profile));
        var input = mode.Input switch { Input.Optical => "SPDIF", Input.Usb => "USB", _ => null };
        if (input is not null && Tree.Text(tree, Tree.InputMode) != input)
        {
            await Write(tree, Tree.InputMode, input);
            if (to != from) tree = await Reread(tree);
        }
        if (to != from) await Write(tree, Tree.OutputMode, to);
        if (switches.Count > 0)
        {
            // Each as its own button does it, on the output that is live by now. An EQ profile can
            // bring its own loudness and crossfeed along, so they are looked at again first.
            var now = await ReadTree();
            foreach (var part in switches) await Apply(now, part.Path, part.Target, part.Before, to);
        }
        if (target is { } goal && _volume[to] != goal) await MoveVolume(to, goal, ceiling);
        if (mode.ProfileId is not null) await ReadProfiles();
        var after = Snapshot(await ReadTree());
        if (target is null && lowered is { } loudBefore && cap is { } quiet) Noticed?.Invoke(Notice.TurnedDown(ToOutput(to), loudBefore, quiet));
        return home.With(before, after, mode);
    }

    /// <summary>
    /// Back to how the amp was set before modes were picked, in the order a mode is set in:
    /// quieter first, the EQ before anything is switched, louder last.
    ///
    /// The volume is the one thing that is not simply put back, because what is remembered can be
    /// many modes old and a level is the one setting that can startle. No output is left louder
    /// than it was before the modes. And one is turned up in two cases only: an output that comes
    /// back has come on no louder than an output may come on, and is turned up again to where it
    /// was set a moment ago; and a level that the mode set last put in place of another is taken
    /// back. The level of an output that is not live afterwards is only ever turned down.
    /// </summary>
    private async Task GoHome(JsonNode tree, Home home)
    {
        var from = Live;
        var to = home.Output is { } was ? ToName(was) : from;
        var other = to == Rca ? Headphone : Rca;
        var (mine, theirs) = (home.Of(ToOutput(to)), home.Of(ToOutput(other)));
        // What belongs to the output we are leaving is put back while it is still the live one,
        // the way its own buttons do it. The rest once the output we end on is live.
        var leaving = new List<(IReadOnlyList<string> Path, Func<JsonNode, JsonNode> Target, Func<JsonNode, JsonNode, string, Task>? Before, string Output)>();
        var staying = new List<(IReadOnlyList<string> Path, Func<JsonNode, JsonNode> Target, Func<JsonNode, JsonNode, string, Task>? Before, string Output)>();
        foreach (var (output, part) in new[] { (other, theirs), (to, mine) })
        {
            var switches = to != from && output == from ? leaving : staying;
            if (part.Loudness is { } loudness) switches.Add((Tree.Loudness(output), _ => loudness ? "ON" : "OFF", null, output));
            if (part.Crossfeed is { } crossfeed) switches.Add((Tree.Crossfeed(output), _ => crossfeed ? "ON" : "OFF", null, output));
        }
        if (home.Led is { } led) staying.Add((Tree.LedMode, current => LedTarget(current, led), RememberLedMode, to));
        foreach (var part in leaving.Concat(staying)) Located(tree, part.Path); // a firmware without one of them: stop before anything is switched
        _log("going back to how the amp was set before modes were picked");

        var ceiling = _limits.CeilingOf(ToOutput(to));
        double? goal = null; // where the output we end on is taken; null: its level is left alone
        if (to != from)
        {
            // It comes back: as loud as it is set now, if that is no louder than before the modes,
            // and on the way there no louder than an output may come on.
            var now = await ReadVolume(to);
            goal = mine.LevelDb is { } before ? Math.Min(Volume.RoundHalf(before), now) : now;
            await LowerBeforeSwitch(to, _limits.StartOf(ToOutput(to)) is { } start ? Math.Min(goal.Value, start) : goal, now);
        }
        else if (home.Own is { } own && own.Output == ToOutput(to))
        {
            // It stays, and the mode set last gave it a level of its own: that is taken back.
            goal = Math.Min(Volume.RoundHalf(own.LevelDb), mine.LevelDb ?? own.LevelDb);
            if (await ReadVolume(to, _timings.JustRead) > goal) await MoveVolume(to, goal.Value, goal.Value);
        }

        if (mine.ProfileId is not null || theirs.ProfileId is not null)
        {
            await ReadProfiles(_timings.Fresh);
            foreach (var (output, part) in new[] { (to, mine), (other, theirs) })
                if (part.ProfileId is { } id && ActiveProfile(output) != id && long.TryParse(id, out var number)) await _device.ActivateProfile(number);
        }
        if (leaving.Count > 0)
        {
            var now = await ReadTree(); // an EQ profile can bring its own loudness and crossfeed along
            foreach (var part in leaving) await Apply(now, part.Path, part.Target, part.Before, part.Output);
        }
        var input = home.Input switch { Input.Optical => "SPDIF", Input.Usb => "USB", _ => null };
        if (input is not null && Tree.Text(tree, Tree.InputMode) != input)
        {
            await Write(tree, Tree.InputMode, input);
            if (to != from) tree = await Reread(tree);
        }
        if (to != from) await Write(tree, Tree.OutputMode, to);
        if (staying.Count > 0)
        {
            var now = await ReadTree();
            foreach (var part in staying) await Apply(now, part.Path, part.Target, part.Before, part.Output);
        }
        if (goal is { } level && _volume[to] < Math.Min(level, ceiling)) await MoveVolume(to, Math.Min(level, ceiling), ceiling);
        if (theirs.LevelDb is { } quiet && await ReadVolume(other) > quiet) await MoveVolume(other, quiet, quiet);
        if (mine.ProfileId is not null || theirs.ProfileId is not null) await ReadProfiles();
        await ReadTree();
    }

    /// <summary>Everything a mode can change, as the amp has it in this reading.</summary>
    private Setup Snapshot(JsonNode tree)
    {
        return new Setup
        {
            Output = ToOutput(Tree.Text(tree, Tree.OutputMode) is Headphone or Rca ? Tree.Text(tree, Tree.OutputMode)! : Live),
            Input = Tree.Text(tree, Tree.InputMode) == "SPDIF" ? Input.Optical : Input.Usb,
            Led = Tree.Text(tree, Tree.LedMode) != "OFF",
            Headphones = Of(Headphone),
            Speakers = Of(Rca),
        };

        OutputSetup Of(string output) => new()
        {
            ProfileId = ActiveProfile(output),
            LevelDb = _volume[output],
            Loudness = Tree.Text(tree, Tree.Loudness(output)) == "ON",
            Crossfeed = Tree.Text(tree, Tree.Crossfeed(output)) == "ON",
        };
    }

    /// <summary>The EQ profile that is active for an output, as far as the profiles have been read.</summary>
    private string? ActiveProfile(string output) =>
        _profiles.FirstOrDefault(profile => Tree.AsText(profile["Type"]) == output && profile["Active"] is JsonValue flag && flag.TryGetValue<bool>(out var on) && on) is { } active
            ? Tree.AsText(active["ID"])
            : null;

    /// <summary>
    /// For a second write to the same group. Firmware that resets what a write leaves out is sent
    /// the whole group each time, as it was read, so the group has to be read again in between
    /// or the second write takes back the first.
    /// </summary>
    private async Task<JsonNode> Reread(JsonNode tree) => _caps.PartialUpdates ? tree : await ReadTree();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _loop.Run(async () =>
        {
            _retryRound++;
            _refreshRound++;
            // After whatever is in progress, not under it, so that a mode is not cut off between
            // two of its commands. And for good: whatever is still on its way from the user
            // interface would otherwise open the port again, with nobody left to close it.
            await Exclusive(() => _device.Shut());
        });
        _loop.Dispose();
    }

    // ---- One thing at a time ------------------------------------------------------------------

    /// <summary>
    /// Runs <paramref name="work"/> when everything queued before it has finished. A press is
    /// several commands (read, turn down, switch, read again) that must not mix with another's.
    /// </summary>
    private Task<T> Exclusive<T>(Func<Task<T>> work)
    {
        var before = _tail;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tail = done.Task;
        return Turn();

        async Task<T> Turn()
        {
            await before;
            try { return await work(); }
            finally { done.SetResult(); }
        }
    }

    private Task Exclusive(Func<Task> work) => Exclusive(async () =>
    {
        await work();
        return true;
    });

    /// <summary>
    /// The same for something the user did. When the user's operation before it has only just
    /// found the amp out of reach, it fails with that at once: five presses do not wait out five timeouts.
    /// </summary>
    private Task Operate(Func<Task> work)
    {
        _operatedAt = Now;
        return Exclusive(async () =>
        {
            if (_error is not null && Now - _operationFailedAt < 300) throw _error;
            try { await work(); }
            catch (Exception problem)
            {
                if (problem is DeviceException device) Failed(device);
                _operationFailedAt = Now;
                throw;
            }
        });
    }

    /// <summary>
    /// Runs what the user asked for. It never throws: what the amp refuses is told once, and an
    /// amp that cannot be reached shows as that. Afterwards whatever is shown and no longer
    /// current is read again, once nobody has done anything for <paramref name="quiet"/>.
    /// </summary>
    private async Task Attempt(string what, Func<Task> work, TimeSpan? quiet = null, bool endsRise = true)
    {
        if (endsRise) EndRise(); // anything else the user does ends a rise that is under way
        try
        {
            await work();
            RefreshSoon(_timings.Fresh, quiet);
        }
        catch (Exception problem)
        {
            _log($"{what}: {Details(problem)}");
            if (problem is DeviceException { IsLink: true }) return; // the views show that the amp is away, and why
            Noticed?.Invoke(new Notice(NoticeKind.Failure, problem is DeviceException { Fault: Fault.Rejected } ? "The amp said no" : $"{what} did not work", problem.Message));
        }
    }

    /// <summary>
    /// For what runs later with nobody waiting for it: a refresh, the next look for the amp, the
    /// self-test. What was not foreseen there would otherwise be lost with the task and leave the
    /// views standing still without a word; it goes into the log in full, and is told once.
    /// </summary>
    private async Task Unattended(string what, Func<Task> work)
    {
        try { await work(); }
        catch (Exception problem)
        {
            _log($"{what}: {Details(problem)}");
            if (problem is not DeviceException && _told.Add($"{what} {problem.GetType().Name}"))
                Noticed?.Invoke(new Notice(NoticeKind.Failure, "Something went wrong", $"While {what}: {problem.Message} The details are in amp.log."));
        }
    }

    /// <summary>What the amp or the port said, in its own words; for anything unforeseen also what it was and where.</summary>
    private static string Details(Exception problem) => problem is DeviceException ? problem.Message : problem.ToString();

    // ---- Readings -------------------------------------------------------------------------

    /// <summary>The settings, read again unless the last reading is no older than <paramref name="maxAge"/>.</summary>
    private Task<JsonNode> ReadTree(TimeSpan maxAge = default)
    {
        if (_tree is not null && Now - _treeAt < maxAge.TotalMilliseconds) return Task.FromResult(_tree);
        return _treeInFlight ??= Read();

        async Task<JsonNode> Read()
        {
            await Task.Yield(); // so that _treeInFlight is set before this can end
            try
            {
                var described = await _device.Describe();
                if (described["Configuration"] is not JsonObject tree) throw new DeviceException("Describe came back without a Configuration.", Fault.BadReply);
                (_tree, _treeAt) = (tree, Now);
                _firmware = Tree.AsText(described["Firmware"]) ?? _firmware;
                _output = Tree.Text(tree, Tree.OutputMode) is Headphone or Rca ? Tree.Text(tree, Tree.OutputMode) : _output;
                Publish();
                ConsiderSelfTest();
                return tree;
            }
            finally { _treeInFlight = null; }
        }
    }

    private async Task<double> ReadVolume(string output, TimeSpan maxAge = default)
    {
        if (_volume[output] is not { } level || Now - _volumeAt[output] >= maxAge.TotalMilliseconds) NoteVolume(output, level = await _device.GetVolume(output));
        return level;
    }

    private async Task ReadProfiles(TimeSpan maxAge = default)
    {
        if (_profilesAt != 0 && Now - _profilesAt < maxAge.TotalMilliseconds) return;
        (_profiles, _profilesAt) = (await _device.ListProfiles(), Now);
        Publish();
    }

    private void NoteVolume(string output, double level)
    {
        (_volume[output], _volumeAt[output]) = (level, Now);
        Publish();
    }

    // ---- Volume ---------------------------------------------------------------------------

    /// <summary>
    /// One relative step, applied exactly once. Resolves with how much of it took effect: when
    /// the answer is lost, the level itself tells whether the amp had heard the command.
    /// </summary>
    private async Task<double> StepVolume(string output, double delta)
    {
        var before = _volume[output];
        try
        {
            NoteVolume(output, await _device.UpdateVolume(output, delta));
            return delta;
        }
        catch (DeviceException problem) when (problem.IsUnanswered)
        {
            _log($"no answer to a step of {delta} dB ({problem.Fault}); reading the level to see whether it ran");
            NoteVolume(output, await _device.GetVolume(output)); // throws if the amp is really gone
            return _volume[output] == before ? 0 : delta;
        }
    }

    /// <summary>Walks an output to a level, at most 10 dB at a time and never above <paramref name="ceiling"/>; resolves with the level reached.</summary>
    private async Task<double> MoveVolume(string output, double target, double ceiling)
    {
        var from = await ReadVolume(output, _timings.JustRead);
        return await _device.SetVolume(output, target, ceiling, from, level => NoteVolume(output, level));
    }

    /// <summary>
    /// Turns an output that is not live yet down to <paramref name="cap"/> if it is above it, so
    /// that nothing is heard at the old level. Resolves with the level it was at, when it had to
    /// lower it. Throws when that does not work; then nothing may be switched.
    /// </summary>
    private async Task<double?> LowerBeforeSwitch(string output, double? cap, double? known = null)
    {
        if (cap is not { } limit) return null;
        var level = known ?? await ReadVolume(output); // known: read a moment ago, by whoever asks
        if (level <= limit) return null;
        _log($"{Name(output)} are at {Volume.Format(level)} dB; lowering to {Volume.Format(limit)} dB before switching");
        var now = await MoveVolume(output, limit, limit);
        if (now > limit + 0.25) throw new DeviceException($"Could not lower the {Name(output)} to {Volume.Format(limit)} dB (still {Volume.Format(now)} dB), so nothing was switched.", Fault.Refused);
        return level;
    }

    private void EndRise()
    {
        _wantTarget = null;
        if (_wantDelta > 0) _wantDelta = 0;
        Publish();
    }

    private bool HasTurn => _wantTarget is not null || Math.Abs(_wantDelta) >= 0.5;

    /// <summary>Applies what has been turned, in as few commands as possible: turns that arrive during one command go into the next.</summary>
    private async Task Drive()
    {
        if (_driving) return;
        (_driving, _turnOutput, _misses) = (true, null, 0);
        try
        {
            await Attempt("Volume", async () =>
            {
                // Each step queues on its own, so a button pressed meanwhile gets in between.
                while (HasTurn) await Operate(Step);
            }, quiet: TimeSpan.FromSeconds(1), endsRise: false);
        }
        finally
        {
            (_driving, _wantDelta, _wantTarget, _turnOutput) = (false, 0, null, null);
            Publish(); // nothing is rising any more
        }
    }

    private async Task Step()
    {
        if (!HasTurn) return;
        // After a pause, somebody may have used the amp itself: ask which output is live.
        var first = _turnOutput is null;
        if (first && Now - _turnAt >= _timings.Fresh.TotalMilliseconds) await ReadTree(_timings.Fresh);
        var output = Live;
        // The other output went live in the middle of the turn: turning up was not meant for that one.
        var other = output != _turnOutput;
        if (other && !first) EndRise();
        _turnOutput = output;
        if (!HasTurn) return;
        // Before turning up, also ask how loud it is: the ceiling has to hold against the real
        // level, not a remembered one. Turning down does without, so it takes effect sooner.
        var up = _wantTarget is not null || _wantDelta > 0;
        if (_volume[output] is null || up) await ReadVolume(output, other ? _timings.Fresh : TimeSpan.MaxValue);
        var level = _volume[output]!.Value;
        var ceiling = _limits.CeilingOf(ToOutput(output));
        var want = _wantTarget is { } target ? target - level : _wantDelta;
        var delta = Volume.NextStep(level, want, ceiling);
        if (delta > 0) delta = Math.Min(delta, _timings.RiseStepDb); // up at a pace that leaves time to let go
        _turnAt = Now;
        if (delta == 0)
        {
            (_wantDelta, _wantTarget) = (0, null); // there, or at the ceiling or the floor: nothing of this turn is kept
            return;
        }
        var applied = await StepVolume(output, delta);
        if (_wantTarget is null) _wantDelta = Math.Sign(_wantDelta) == Math.Sign(delta) ? _wantDelta - applied : _wantDelta;
        Publish(); // the level has been shown already; where it is heading is less far now
        _turnAt = Now;
        if (applied != 0) _misses = 0;
        else if (++_misses > 2) throw new DeviceException("The amp does not react to volume commands.", Fault.Refused);
    }

    // ---- Settings -------------------------------------------------------------------------

    /// <summary>Writes one setting. What is temporary goes through "Audition", which spares the amp's flash memory.</summary>
    private Task Write(JsonNode tree, IReadOnlyList<string> path, JsonNode value, bool temporary = false) =>
        _device.ApplySettings(Tree.Patch(tree, path, value, _caps), audition: temporary && _caps.Audition);

    /// <summary>The value a setting has in this reading; throws when the firmware has no such setting.</summary>
    private static JsonNode Located(JsonNode tree, IReadOnlyList<string> path) =>
        Tree.Current(tree, path) ?? throw new DeviceException($"This firmware has no setting {string.Join(" → ", path)}.", Fault.Refused);

    /// <summary>
    /// The change itself, inside an operation that has just read <paramref name="tree"/>. Resolves
    /// with whether anything was written: a setting that is already so is left alone.
    /// </summary>
    private async Task<bool> Apply(JsonNode tree, IReadOnlyList<string> path, Func<JsonNode, JsonNode> target, Func<JsonNode, JsonNode, string, Task>? before, string output, bool temporary = false)
    {
        var current = Located(tree, path);
        var next = target(current);
        if (Tree.Same(next, current)) return false; // already so
        if (before is not null) await before(current, next, output);
        _log($"{string.Join(" → ", path)}: {Tree.AsText(current)} → {Tree.AsText(next)}");
        await Write(tree, path, next, temporary);
        return true;
    }

    /// <summary>One setting changed at the user's request: read, change if it is not so already, read again.</summary>
    private Task Change(string what, Func<string, IReadOnlyList<string>> path, Func<JsonNode, string, JsonNode> target,
        Func<JsonNode, JsonNode, string, Task>? before = null, Action? after = null, bool temporary = false) => _loop.Run(() => Attempt(what, () => Operate(async () =>
    {
        var tree = await ReadTree(_timings.Fresh);
        var output = Live;
        if (await Apply(tree, path(output), current => target(current, output), before, output, temporary)) await ReadTree();
        after?.Invoke();
    })));

    /// <summary>The LED has more than one way of being on (always, standby after five minutes, with the screen); off and on again keeps the user's.</summary>
    private JsonNode LedTarget(JsonNode current, bool on)
    {
        if (!on) return "OFF";
        return Tree.AsText(current) == "OFF" ? _memory.LedOnMode ?? "ON" : current.DeepClone();
    }

    private Task RememberLedMode(JsonNode current, JsonNode next, string output)
    {
        if (Tree.AsText(next) == "OFF" && Tree.AsText(current) is { } mode) Remember(_memory with { LedOnMode = mode });
        return Task.CompletedTask;
    }

    private void Remember(AmpMemory memory)
    {
        if (memory == _memory) return;
        _memory = memory;
        try { _store.Save(memory); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { _log($"could not be remembered: {problem.Message}"); }
    }

    // ---- Keeping up to date -------------------------------------------------------------------

    /// <summary>Reads whatever is shown and is older than <paramref name="maxAge"/>. Each reading queues on its own, so that a press gets in between.</summary>
    private async Task RefreshNow(TimeSpan maxAge)
    {
        try
        {
            await Exclusive(() => ReadTree(maxAge));
            await Exclusive(() => ReadVolume(Live, maxAge)); // the settings say which output is live, so this is asked only now
            await Exclusive(() => ReadVolume(Other(Live), maxAge)); // shown beside the switch to that output
            await Exclusive(() => ReadProfiles(maxAge));
        }
        catch (DeviceException problem)
        {
            Failed(problem);
            throw;
        }
    }

    /// <summary>A refresh once nobody has asked for one again for <paramref name="quiet"/>. It is as strict as the strictest of the requests.</summary>
    private void RefreshSoon(TimeSpan maxAge, TimeSpan? quiet = null)
    {
        if (maxAge < _refreshMaxAge) _refreshMaxAge = maxAge;
        var round = ++_refreshRound;
        _ = Unattended("reading the amp", Later);

        async Task Later()
        {
            await Task.Delay(quiet ?? TimeSpan.FromMilliseconds(25));
            if (round != _refreshRound || _disposed) return;
            var age = _refreshMaxAge;
            _refreshMaxAge = TimeSpan.MaxValue;
            try { await RefreshNow(age); }
            catch (DeviceException problem) { _log($"refresh: {problem.Message}"); }
        }
    }

    // ---- Losing the amp and finding it again -----------------------------------------------------

    private void OnAnswered()
    {
        _answers++;
        _answeredAt = DateTimeOffset.UtcNow;
        if (_error is null) return;
        _log("the Element IV answers again");
        (_error, _attempt) = (null, 0);
        _retryRound++;
        Publish();
        RefreshSoon(_timings.Fresh); // a lot may have changed while it was away
    }

    private void OnDisconnected()
    {
        // A handle that went stale is replaced within a moment by whoever was using it; only a
        // port that stays away is worth showing. Answers are counted rather than timed: the last
        // answer and the port closing can fall into the same tick of the clock.
        var answered = _answers;
        _ = Unattended("watching the port", Later);

        async Task Later()
        {
            await Task.Delay(_timings.DisconnectGrace);
            if (_answers == answered && !_disposed) Failed(new DeviceException("The Element IV was disconnected.", Fault.NotFound));
        }
    }

    private void Failed(DeviceException problem)
    {
        if (!problem.IsLink) return;
        var news = _error?.Fault != problem.Fault;
        _error = problem;
        if (news)
        {
            _log($"cannot reach the Element IV: {problem.Message}");
            Publish();
        }
        ScheduleRetry();
    }

    private void ScheduleRetry()
    {
        if (_disposed) return;
        var longest = _error is { IsGone: true } ? _timings.RetryGoneMax : _timings.RetryMax;
        var delay = TimeSpan.FromMilliseconds(Math.Min(longest.TotalMilliseconds, _timings.RetryFirst.TotalMilliseconds * Math.Pow(1.6, _attempt++)));
        var round = ++_retryRound;
        _ = Unattended("looking for the amp", Later);

        async Task Later()
        {
            await Task.Delay(delay);
            if (round == _retryRound && !_disposed) await Retry();
        }
    }

    private async Task Retry()
    {
        if (_error is null) return;
        try
        {
            // An amp that is switched off shows in the list of ports; no need to open anything.
            if (_error.IsGone && !_device.Present())
            {
                ScheduleRetry();
                return;
            }
            await RefreshNow(TimeSpan.Zero);
            // Unless somebody is at the controls right now, do not keep the port any longer than this.
            if (Now - _operatedAt > 1500) await Exclusive(_device.Release);
        }
        catch (DeviceException) { } // Failed has been told, and has scheduled the next look
    }

    // ---- The self-test ------------------------------------------------------------------------

    /// <summary>The test needs the amp, so it runs after the first reading that succeeds, and again when the firmware is not the one it was made with.</summary>
    private void ConsiderSelfTest()
    {
        if (_testing || _disposed) return;
        if (_memory.Capabilities is not null && (_memory.TestedFirmware is null || _firmware is null || _memory.TestedFirmware == _firmware)) return;
        _testing = true;
        _log(_memory.Capabilities is null ? "first contact: testing how this firmware takes settings" : $"the firmware changed from {_memory.TestedFirmware} to {_firmware}; testing again how it takes settings");
        _ = Unattended("testing how the amp takes settings", Later);

        async Task Later()
        {
            await Task.Delay(_timings.SelfTestDelay);
            try
            {
                var result = await Exclusive(() => SelfTest.Run(_device, _log));
                _caps = result.Capabilities;
                Remember(_memory with { Capabilities = result.Capabilities, TestedFirmware = result.Firmware });
                RefreshSoon(TimeSpan.Zero);
            }
            catch (Exception problem) when (problem is DeviceException)
            {
                _log($"the self-test could not finish ({problem.Message}); staying with the usual conventions");
            }
            finally { _testing = false; }
        }
    }

    // ---- What to show ---------------------------------------------------------------------------

    private void Publish()
    {
        var live = Live;
        var profiles = _profiles.Select(profile => new EqProfile(
            Tree.AsText(profile["ID"]) ?? "", Tree.AsText(profile["Name"]) ?? "", Tree.AsText(profile["Type"]) is { } type ? ToOutput(type) : null)).ToList();
        var next = new AmpState
        {
            Link = _error switch
            {
                null => _tree is null ? Link.Connecting : Link.Connected,
                { IsGone: true } => Link.NotFound,
                { Fault: Fault.PortBusy } => Link.Busy,
                _ => Link.NoReply,
            },
            Firmware = _firmware,
            Output = ToOutput(live),
            Input = Tree.Text(_tree, Tree.InputMode) == "SPDIF" ? Input.Optical : Input.Usb,
            HeadphonesDb = _volume[Headphone],
            SpeakersDb = _volume[Rca],
            Muted = IsMuteOffset(Tree.Number(_tree, Tree.OutputOffset(live))),
            Loudness = Tree.Text(_tree, Tree.Loudness(live)) == "ON",
            Crossfeed = Tree.Text(_tree, Tree.Crossfeed(live)) == "ON",
            Led = Tree.Text(_tree, Tree.LedMode) != "OFF",
            Filter = Tree.Text(_tree, Tree.DacFilter) switch { "SLOW ROLLOFF" => DacFilter.Slow, "MIN PHASE" => DacFilter.MinimumPhase, _ => DacFilter.Fast },
            Profiles = profiles.SequenceEqual(_state.Profiles) ? _state.Profiles : profiles,
            ActiveProfile = ActiveProfile(live),
            RisingTo = Heading(live),
            PortOpen = _device.Connected,
            ReadAt = _device.Connected ? null : _answeredAt,
        };
        next = next with { BackFrom = _memory.Home is { } home && home.IsAlive(next, _limits) ? home.Via : null };
        if (next == _state) return;
        _state = next;
        Changed?.Invoke(next);
    }

    /// <summary>
    /// Where the level of <paramref name="output"/> is going while turns upward are applied a step
    /// at a time: the level asked for, or where the turns add up to, no higher than the ceiling.
    /// Null when nothing is rising.
    /// </summary>
    private double? Heading(string output)
    {
        if (_volume[output] is not { } level || (_turnOutput is { } turning && turning != output)) return null;
        var ceiling = _limits.CeilingOf(ToOutput(output));
        var goal = _wantTarget is { } target ? Math.Min(target, ceiling) : _wantDelta > 0 ? Volume.Preview(level, _wantDelta, ceiling) : level;
        return goal > level + 0.25 ? goal : null;
    }

    private static bool IsMuteOffset(double? offset) => offset <= Volume.MuteOffsetDb + 0.25;

    private static string ToName(Output output) => output == Output.Speakers ? Rca : Headphone;

    private static Output ToOutput(string name) => name == Rca ? Output.Speakers : Output.Headphones;

    private static string Name(string output) => output == Rca ? "speakers" : "headphones";

    private static string Other(string output) => output == Rca ? Headphone : Rca;
}
