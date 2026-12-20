namespace ElementIV;

/// <summary>
/// An amp that exists only in memory, for trying the app without the real one. It keeps the rules
/// the real one is driven by: the ceiling, turning an output down before it goes live, a mute that
/// keeps the level, and the order in which a mode is set.
/// </summary>
public sealed class DemoAmp : IAmp
{
    /// <summary>How long one command takes. Tests set it to zero.</summary>
    public TimeSpan Latency { get; init; } = TimeSpan.FromMilliseconds(60);

    /// <summary>How far one step of <see cref="MoveTo"/> raises the level, and how long it waits before the next.</summary>
    public double RiseStepDb { get; init; } = 1;
    public TimeSpan RisePause { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>How long the port stays open after the last command, as the real one's does. Zero: once open, it stays open, as with the real one.</summary>
    public TimeSpan IdleClose { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The clock that says when the amp last answered.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The EQ profiles it has; the first is active.</summary>
    public IReadOnlyList<EqProfile> EqProfiles
    {
        init
        {
            _profiles.Clear();
            _profiles.AddRange(value);
            _profile = value.Count > 0 ? value[0].Id : null;
        }
    }

    private readonly SemaphoreSlim _queue = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<Output, double> _level = new() { [Output.Headphones] = -32, [Output.Speakers] = -24 };
    private readonly Dictionary<Output, bool> _muted = new() { [Output.Headphones] = false, [Output.Speakers] = false };
    private readonly Dictionary<Output, bool> _loudness = new() { [Output.Headphones] = true, [Output.Speakers] = false };
    private readonly Dictionary<Output, bool> _crossfeed = new() { [Output.Headphones] = false, [Output.Speakers] = false };
    private readonly List<EqProfile> _profiles = [new("1", "Flat"), new("2", "Profile 2"), new("3", "Profile 3")];
    private Output _output = Output.Headphones;
    private Input _input = Input.Usb;
    private bool _led = true;
    private DacFilter _filter = DacFilter.Fast;
    private string? _profile = "1";
    private Link _link = Link.Connecting;
    private bool _known; // it has been reached once: until then, as with the real one, there is nothing to show
    private int _move; // every command but a newer MoveTo ends a move that is under way
    private double _nudge; // what is still to be turned down
    private bool _nudging;
    private double? _riseTo; // where upward turns are heading, until they arrive or something else is asked
    private double? _heading; // where a move that rises is going, while it goes
    private bool _portOpen;
    private DateTimeOffset? _answeredAt;
    private int _portRound;
    private Home? _home; // how things were before modes were picked, for a second press of a mode

    public AmpState State { get; private set; } = new();

    public Limits Limits { get; set; } = new();

    public event Action<AmpState>? Changed;

    public event Action<Notice>? Noticed;

    public DemoAmp() => State = Snapshot();

    public void Start() => _ = SetLink(Link.Connected, Latency * 8);

    /// <summary>For showing what the app looks like when the amp cannot be reached.</summary>
    public Task Pretend(Link link) => SetLink(link, TimeSpan.Zero);

    private async Task SetLink(Link link, TimeSpan after)
    {
        if (after > TimeSpan.Zero) await Task.Delay(after);
        _link = link;
        if (link == Link.Connected)
        {
            _known = true;
            Answered();
        }
        Publish();
    }

    public Task Nudge(double deltaDb)
    {
        if (deltaDb > 0) return Rise(deltaDb);
        lock (_gate)
        {
            _nudge += deltaDb;
            if (_nudging) return Task.CompletedTask;
            _nudging = true;
        }
        return Turn();

        // Turns that arrive while a step is under way are added up and go out as the next step.
        async Task Turn()
        {
            try
            {
                while (true)
                {
                    double want;
                    lock (_gate)
                    {
                        want = _nudge;
                        _nudge = 0;
                        if (want == 0) { _nudging = false; return; }
                    }
                    await Do(() => _level[_output] = Volume.Preview(_level[_output], want, Limits.CeilingOf(_output)));
                }
            }
            catch { lock (_gate) { _nudge = 0; _nudging = false; } throw; }
        }
    }

    /// <summary>Upward turns add up to a level to rise to, which <see cref="Volume.RiseTarget"/> keeps within reach.</summary>
    private Task Rise(double deltaDb)
    {
        double target;
        lock (_gate)
        {
            if (_link != Link.Connected) return Task.CompletedTask;
            target = Volume.RiseTarget(_level[_output], _riseTo, deltaDb, Limits.CeilingOf(_output));
            _riseTo = target;
        }
        return Move(target);
    }

    public Task MoveTo(double targetDb)
    {
        lock (_gate) _riseTo = null; // a level somebody pointed at replaces what the turns were heading for
        return Move(targetDb);
    }

    private async Task Move(double targetDb)
    {
        var mine = Interlocked.Increment(ref _move);
        await _queue.WaitAsync();
        try
        {
            if (_link != Link.Connected) return;
            Answered(); // the real one reads the level first
            var output = _output;
            var target = Math.Clamp(Volume.RoundHalf(targetDb), Volume.MinDb, Math.Max(Limits.CeilingOf(output), _level[output]));
            lock (_gate) _heading = target;
            Publish();
            while (mine == Volatile.Read(ref _move))
            {
                var step = Volume.NextStep(_level[output], target - _level[output], Limits.CeilingOf(output));
                if (step == 0) break;
                if (step > 0) step = Math.Min(step, RiseStepDb);
                await Task.Delay(step > 0 ? RisePause : Latency);
                if (mine != Volatile.Read(ref _move)) break;
                _level[output] += step;
                Answered();
                Publish();
            }
        }
        finally
        {
            lock (_gate)
                if (mine == Volatile.Read(ref _move)) _heading = null;
            Publish();
            _queue.Release();
        }
    }

    public Task Hold()
    {
        Interlocked.Increment(ref _move);
        lock (_gate) (_riseTo, _heading) = (null, null);
        Publish();
        return Task.CompletedTask;
    }

    public Task SetMuted(bool muted) => Do(() => _muted[_output] = muted);

    public Task Select(Output output) => Do(async () =>
    {
        if (output == _output) return;
        var cap = Limits.StartOf(output);
        var lowered = await LowerBeforeSwitch(output, cap);
        await Pause();
        _output = output;
        if (lowered is { } from && cap is { } now) Noticed?.Invoke(Notice.TurnedDown(output, from, now));
    });

    public Task Select(Input input) => Do(() => _input = input);

    public Task SetLoudness(bool on) => Do(() => _loudness[_output] = on);

    public Task SetCrossfeed(bool on) => Do(() => _crossfeed[_output] = on);

    public Task SetLed(bool on) => Do(() => _led = on);

    public Task Select(DacFilter filter) => Do(() => _filter = filter);

    public Task ActivateProfile(string id) => Do(() =>
    {
        if (_profiles.All(p => p.Id != id)) throw new InvalidOperationException($"The amp has no EQ profile {id}.");
        _profile = id;
    });

    /// <summary>Sets a mode, or goes back to how things were before modes were picked when that is what a press of it does (<see cref="Mode.LeadsBack"/>).</summary>
    public Task Run(Mode mode) => Do(async () =>
    {
        if (mode.IsEmpty) throw new InvalidOperationException("Nothing is chosen for this mode.");
        var now = Snapshot();
        var going = now.CanGoBack;
        if (mode.LeadsBack(now, Limits))
        {
            await GoHome(_home!);
            _home = null;
            return;
        }
        var before = Setup();
        await Set(mode);
        var home = (going ? _home! : new Home()).With(before, Setup(), mode);
        _home = home.IsEmpty ? null : home;
    });

    private async Task Set(Mode mode)
    {
        var from = _output;
        var to = mode.Output ?? from;
        var target = mode.VolumeDb is { } wanted ? Math.Min(Volume.RoundHalf(wanted), Limits.CeilingOf(to)) : (double?)null;
        // Quieter first, on the output we are going to, before it can be heard. Then the EQ: the one
        // step that can be refused, so it comes before anything is switched. Output after that, and
        // louder last.
        var cap = target ?? (to == from ? null : Limits.StartOf(to));
        var lowered = await LowerBeforeSwitch(to, cap);
        if (mode.ProfileId is { } id)
        {
            if (_profiles.All(p => p.Id != id)) throw new InvalidOperationException($"The amp has no EQ profile {id}.");
            await Pause();
            _profile = id;
        }
        if (mode.Input is { } input && input != _input) { await Pause(); _input = input; }
        if (to != from) { await Pause(); _output = to; }
        if (mode.Loudness != Switch.Leave) { await Pause(); _loudness[to] = mode.Loudness == Switch.On; }
        if (mode.Crossfeed != Switch.Leave) { await Pause(); _crossfeed[to] = mode.Crossfeed == Switch.On; }
        if (mode.Led != Switch.Leave) { await Pause(); _led = mode.Led == Switch.On; }
        Publish();
        if (target is { } goal) await Walk(to, goal);
        if (target is null && lowered is { } loudBefore && cap is { } quiet) Noticed?.Invoke(Notice.TurnedDown(to, loudBefore, quiet));
    }

    /// <summary>
    /// The way back, in the order a mode is set in, with the rules of the real amp for the volume:
    /// no output is left louder than before the modes, an output that comes back comes on quietly
    /// and is turned up again to where it was set, and a level that the mode set last put in place
    /// of another is taken back. The level of the other output is only ever turned down.
    /// </summary>
    private async Task GoHome(Home home)
    {
        var from = _output;
        var to = home.Output ?? from;
        var other = to == Output.Headphones ? Output.Speakers : Output.Headphones;
        var (mine, theirs) = (home.Of(to), home.Of(other));
        double? goal = null; // where the output we end on is taken; null: its level is left alone
        if (to != from)
        {
            goal = mine.LevelDb is { } before ? Math.Min(Volume.RoundHalf(before), _level[to]) : _level[to];
            await LowerBeforeSwitch(to, Limits.StartOf(to) is { } start ? Math.Min(goal.Value, start) : goal);
        }
        else if (home.Own is { } own && own.Output == to)
        {
            goal = Math.Min(Volume.RoundHalf(own.LevelDb), mine.LevelDb ?? own.LevelDb);
            if (_level[to] > goal) await Walk(to, goal.Value);
        }
        // The simulated amp keeps one EQ profile for both outputs.
        if ((mine.ProfileId ?? theirs.ProfileId) is { } id && id != _profile)
        {
            if (_profiles.All(p => p.Id != id)) throw new InvalidOperationException($"The amp has no EQ profile {id}.");
            await Pause();
            _profile = id;
        }
        foreach (var (output, part) in new[] { (other, theirs), (to, mine) })
        {
            if (to == from || output != from) continue; // what belongs to the output being left, while it is still live
            if (part.Loudness is { } loudness && loudness != _loudness[output]) { await Pause(); _loudness[output] = loudness; }
            if (part.Crossfeed is { } crossfeed && crossfeed != _crossfeed[output]) { await Pause(); _crossfeed[output] = crossfeed; }
        }
        if (home.Input is { } input && input != _input) { await Pause(); _input = input; }
        if (to != from) { await Pause(); _output = to; }
        foreach (var (output, part) in new[] { (other, theirs), (to, mine) })
        {
            if (to != from && output == from) continue;
            if (part.Loudness is { } loudness && loudness != _loudness[output]) { await Pause(); _loudness[output] = loudness; }
            if (part.Crossfeed is { } crossfeed && crossfeed != _crossfeed[output]) { await Pause(); _crossfeed[output] = crossfeed; }
        }
        if (home.Led is { } led && led != _led) { await Pause(); _led = led; }
        Publish();
        if (goal is { } level && _level[to] < Math.Min(level, Limits.CeilingOf(to))) await Walk(to, Math.Min(level, Limits.CeilingOf(to)));
        if (theirs.LevelDb is { } quiet && _level[other] > quiet) await Walk(other, quiet);
    }

    /// <summary>Takes an output to a level in the steps the amp takes, never above its ceiling.</summary>
    private async Task Walk(Output output, double goal)
    {
        while (_level[output] != goal)
        {
            var step = Volume.NextStep(_level[output], goal - _level[output], Limits.CeilingOf(output));
            if (step == 0) break;
            await Pause();
            _level[output] += step;
            Publish();
        }
    }

    /// <summary>Everything a mode can change, as it is now.</summary>
    private Setup Setup()
    {
        return new Setup { Output = _output, Input = _input, Led = _led, Headphones = Of(Output.Headphones), Speakers = Of(Output.Speakers) };

        OutputSetup Of(Output output) => new() { ProfileId = _profile, LevelDb = _level[output], Loudness = _loudness[output], Crossfeed = _crossfeed[output] };
    }

    public Task Refresh() => _link == Link.Connected ? Do(Pause) : LookAgain();

    /// <summary>Nothing but the app changes the simulated amp, so there is nothing to follow.</summary>
    public void Follow(TimeSpan? every) { }

    public async Task<AmpState> Read()
    {
        await Refresh();
        return State;
    }

    /// <summary>What "Look again" does while the amp is out of reach: it looks, and finds what there is.</summary>
    private async Task LookAgain()
    {
        var was = _link;
        if (was == Link.Connecting) return;
        _link = Link.Connecting;
        Publish();
        await Task.Delay(Latency * 8);
        if (_link != Link.Connecting) return;
        _link = was;
        Publish();
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _move);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Turns an output that is not live yet down to <paramref name="cap"/> if it is above it, so that
    /// nothing is heard at the old level. Returns the level it was at when it had to do so.
    /// </summary>
    private async Task<double?> LowerBeforeSwitch(Output output, double? cap)
    {
        if (cap is not { } limit || _level[output] <= limit) return null;
        var was = _level[output];
        while (_level[output] > limit)
        {
            await Pause();
            _level[output] += Volume.NextStep(_level[output], limit - _level[output], limit);
        }
        return was;
    }

    private Task Do(Action change) => Do(() => { change(); return Task.CompletedTask; }, pauseFirst: true);

    private Task Do(Func<Task> work) => Do(work, pauseFirst: false);

    private async Task Do(Func<Task> work, bool pauseFirst)
    {
        Interlocked.Increment(ref _move);
        lock (_gate) (_riseTo, _heading) = (null, null);
        await _queue.WaitAsync();
        try
        {
            if (_link != Link.Connected) return;
            if (pauseFirst) await Pause();
            await work();
            Answered();
        }
        catch (InvalidOperationException refused)
        {
            Noticed?.Invoke(new Notice(NoticeKind.Failure, "The amp said no", refused.Message));
        }
        finally
        {
            Publish();
            _queue.Release();
        }
    }

    private Task Pause() => Latency > TimeSpan.Zero ? Task.Delay(Latency) : Task.CompletedTask;

    /// <summary>The amp has answered: its port is open, and is given back after <see cref="IdleClose"/> of quiet.</summary>
    private void Answered()
    {
        int round;
        lock (_gate)
        {
            _answeredAt = Clock.GetUtcNow();
            _portOpen = true;
            round = ++_portRound;
        }
        if (IdleClose > TimeSpan.Zero) _ = CloseLater();

        async Task CloseLater()
        {
            await Task.Delay(IdleClose);
            lock (_gate)
            {
                if (round != _portRound) return;
                _portOpen = false;
            }
            Publish();
        }
    }

    private AmpState Snapshot()
    {
        var state = new AmpState
        {
            Link = _link,
            Firmware = "demo",
            Output = _output,
            Input = _input,
            HeadphonesDb = _known ? _level[Output.Headphones] : null,
            SpeakersDb = _known ? _level[Output.Speakers] : null,
            Muted = _muted[_output],
            Loudness = _loudness[_output],
            Crossfeed = _crossfeed[_output],
            Led = _led,
            Filter = _filter,
            Profiles = _known ? _profiles : [],
            ActiveProfile = _known ? _profile : null,
            PortOpen = _link == Link.Connected && _portOpen,
            ReadAt = _link == Link.Connected && _portOpen ? null : _answeredAt,
        };
        if (_heading is { } heading && heading > _level[_output] + 0.25) state = state with { RisingTo = Math.Min(heading, Math.Max(Limits.CeilingOf(_output), _level[_output])) };
        return state with { BackFrom = _home is { } home && home.IsAlive(state, Limits) ? home.Via : null };
    }

    private void Publish()
    {
        var next = Snapshot();
        if (next == State) return;
        State = next;
        Changed?.Invoke(next);
    }
}
