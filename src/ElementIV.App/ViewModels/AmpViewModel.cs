using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace ElementIV.App.ViewModels;

/// <summary>
/// What both views show and do. The panel and the floating widget are two drawings of this one
/// object, which is why they cannot disagree.
/// </summary>
public sealed class AmpViewModel : Observable
{
    /// <summary>Where the bar turns amber and where it turns red.</summary>
    public const double MidFromDb = -30, HighFromDb = -10;

    /// <summary>One click of the − and + buttons, one notch of the wheel.</summary>
    public const double StepDb = 1;

    private static readonly TimeSpan NoticeStays = TimeSpan.FromSeconds(5);

    private readonly IAmp _amp;
    private readonly bool _simulated;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = NoticeStays };
    private AmpState _state;
    private Notice? _notice;
    private double? _target;
    private double _wheel; // what the wheel has turned that has not made half a decibel yet

    /// <param name="simulated">The amp is the one in memory; the views say so instead of "Connected".</param>
    public AmpViewModel(IAmp amp, IEnumerable<Mode> modes, bool simulated = false)
    {
        _amp = amp;
        _simulated = simulated;
        _state = amp.State;
        SetModes([.. modes]);
        amp.Changed += state => OnUi(() => Apply(state));
        amp.Noticed += notice => OnUi(() => Show(notice));
        _noticeTimer.Tick += (_, _) => EndNotice();

        VolumeUp = new Command(() => Turn(1));
        VolumeDown = new Command(() => Turn(-1));
        MoveToFraction = new Command(fraction => MoveTo(Convert.ToDouble(fraction)));
        MoveEnded = new Command(EndMove);
        ToggleMute = new Command(() => Fire(_amp.SetMuted(!_state.Muted)));
        SelectHeadphones = new Command(() => Fire(_amp.Select(Output.Headphones)));
        SelectSpeakers = new Command(() => Fire(_amp.Select(Output.Speakers)));
        ToggleOutput = new Command(() => Fire(_amp.Select(_state.Output == Output.Headphones ? Output.Speakers : Output.Headphones)));
        SelectUsb = new Command(() => Fire(_amp.Select(Input.Usb)));
        SelectOptical = new Command(() => Fire(_amp.Select(Input.Optical)));
        SelectFast = new Command(() => Fire(_amp.Select(DacFilter.Fast)));
        SelectSlow = new Command(() => Fire(_amp.Select(DacFilter.Slow)));
        SelectMinimumPhase = new Command(() => Fire(_amp.Select(DacFilter.MinimumPhase)));
        NextFilter = new Command(() => Fire(_amp.Select((DacFilter)(((int)_state.Filter + 1) % 3))));
        ToggleLoudness = new Command(() => Fire(_amp.SetLoudness(!_state.Loudness)));
        ToggleCrossfeed = new Command(() => Fire(_amp.SetCrossfeed(!_state.Crossfeed)));
        ToggleLed = new Command(() => Fire(_amp.SetLed(!_state.Led)));
        LookAgain = new Command(() => Fire(_amp.Refresh()));
        Apply(_state);
    }

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    /// <summary>The user's own modes, in their order. There are none until one is added.</summary>
    public ObservableCollection<ModeItem> Modes { get; } = [];

    /// <summary>A mode was added, changed, moved or removed.</summary>
    public event Action? ModesChanged;

    /// <summary>A mode's own menu asked for it to be changed or removed; the number is its place in the row.</summary>
    public event Action<int>? EditModeRequested;

    public event Action<int>? RemoveModeRequested;

    public void SetModes(IReadOnlyList<Mode> modes)
    {
        Modes.Clear();
        for (var i = 0; i < modes.Count; i++)
        {
            var (mode, place) = (modes[i], i);
            Modes.Add(new ModeItem(mode, ModeText.Label(mode, place),
                run: new Command(() => Fire(_amp.Run(mode))),
                edit: new Command(() => EditModeRequested?.Invoke(place)),
                remove: new Command(() => RemoveModeRequested?.Invoke(place))));
        }
        LightModes();
        Raise(nameof(HasModes));
        ModesChanged?.Invoke();
    }

    /// <summary>
    /// Which modes are in use, and for which of them a click leads back to how the amp was set
    /// before modes were picked.
    /// </summary>
    private void LightModes()
    {
        // The state was put together with the limits of its time. A ceiling moved since can take the
        // mode that was set last out of use, and then nothing leads back from it any more.
        var state = _state.BackFrom is { } last && !last.Matches(_state, _amp.Limits) ? _state with { BackFrom = null } : _state;
        foreach (var mode in Modes)
        {
            mode.IsActive = mode.Mode.Matches(state, _amp.Limits);
            mode.GoesBack = mode.Mode.LeadsBack(state, _amp.Limits);
        }
    }

    public ICommand VolumeUp { get; }
    public ICommand VolumeDown { get; }
    public ICommand MoveToFraction { get; }
    public ICommand MoveEnded { get; }
    public ICommand ToggleMute { get; }
    public ICommand SelectHeadphones { get; }
    public ICommand SelectSpeakers { get; }
    public ICommand ToggleOutput { get; }
    public ICommand SelectUsb { get; }
    public ICommand SelectOptical { get; }
    public ICommand SelectFast { get; }
    public ICommand SelectSlow { get; }
    public ICommand SelectMinimumPhase { get; }
    public ICommand NextFilter { get; }
    public ICommand ToggleLoudness { get; }
    public ICommand ToggleCrossfeed { get; }
    public ICommand ToggleLed { get; }
    public ICommand LookAgain { get; }

    // ---- the connection
    public bool IsConnected => _state.Link == Link.Connected;
    public bool IsConnecting => _state.Link == Link.Connecting;
    public bool IsNotFound => _state.Link == Link.NotFound;
    public bool IsBusy => _state.Link == Link.Busy;
    public bool IsNoReply => _state.Link == Link.NoReply;
    public bool IsOut => _state.Link is Link.NotFound or Link.Busy or Link.NoReply;

    public string Status => _state.Link switch
    {
        Link.Connected => _simulated ? "Simulated amp" : "Connected",
        Link.Connecting => "Looking for the amp",
        Link.NotFound => "Not found",
        Link.Busy => "In use by another app",
        _ => "Not answering",
    };

    public bool IsSimulated => _simulated;

    public string OutTitle => _state.Link switch
    {
        Link.NotFound => "Element IV not found",
        Link.Busy => "Another app is using the amp",
        Link.NoReply => "The Element IV is not answering",
        _ => "",
    };

    public string OutText => _state.Link switch
    {
        Link.NotFound => "Is it switched on and plugged in by USB? The widget keeps looking.",
        Link.Busy => "Only one app can talk to the amp at a time. Close JDS Labs Core or the Stream Deck app and the widget reconnects by itself.",
        Link.NoReply => "It is connected but silent. Switching it off and on usually helps.",
        _ => "",
    };

    // ---- the level
    private double Ceiling => _amp.Limits.CeilingOf(_state.Output);

    /// <summary>The user's limits. Setting them takes effect at once.</summary>
    public Limits Limits
    {
        get => _amp.Limits;
        set
        {
            if (_amp.Limits == value) return;
            _amp.Limits = value;
            LightModes(); // a mode that is only a level is in use at that level or, if that is lower, at the ceiling
            RaiseAll();
            LimitsChanged?.Invoke();
        }
    }

    /// <summary>For whoever shows something that a ceiling cuts off, without it being about the amp's state.</summary>
    public event Action? LimitsChanged;

    /// <summary>"−32.0"; the unit stands next to it.</summary>
    public string Level => Volume.Format(_state.VolumeDb);

    public double Fraction => _state.VolumeDb is { } level ? Volume.Fraction(level, Ceiling) : 0;

    /// <summary>Where the pointer has asked the level to go while it is still on its way; otherwise nothing.</summary>
    public double? Target
    {
        get => _target;
        private set => Set(ref _target, value);
    }

    public double MidFrom => Volume.Fraction(MidFromDb, Ceiling);

    public double HighFrom => Volume.Fraction(HighFromDb, Ceiling);

    public bool IsMuted => _state.Muted;

    public bool AtCeiling => _state.VolumeDb >= Ceiling;

    /// <summary>The line under the bar that explains what is unusual about the level, when something is.</summary>
    public string? LevelHint =>
        IsMuted ? "Muted. Your level is kept, and unmuting brings it back."
        : AtCeiling ? "The level stops here. You set the ceiling in Settings."
        : null;

    public bool HasLevelHint => LevelHint is not null;

    /// <summary>"0", "−10": the top of the bar, next to its lock.</summary>
    public string CeilingLabel => Volume.Format(Ceiling).Replace(".0", "");

    public string FloorLabel => Volume.Format(Volume.FloorDb).Replace(".0", "");

    public IReadOnlyList<string> ScaleLabels
    {
        get
        {
            var top = Ceiling;
            return [.. Enumerable.Range(0, 4).Select(i => Volume.Format(Volume.RoundHalf(Volume.FloorDb + (top - Volume.FloorDb) * i / 4)).Replace(".0", ""))];
        }
    }

    // ---- what is switched
    public bool IsHeadphones => _state.Output == Output.Headphones;
    public bool IsSpeakers => _state.Output == Output.Speakers;
    public string OutputName => IsHeadphones ? "Headphones" : "Speakers";
    public string OutputCaption => $"{OutputName} volume";
    public string RingCaption => $"dB · {OutputName}";
    public bool IsUsb => _state.Input == Input.Usb;
    public bool IsOptical => _state.Input == Input.Optical;
    public bool IsFast => _state.Filter == DacFilter.Fast;
    public bool IsSlow => _state.Filter == DacFilter.Slow;
    public bool IsMinimumPhase => _state.Filter == DacFilter.MinimumPhase;
    public string FilterCaption => "Filter: " + _state.Filter switch { DacFilter.Fast => "Fast", DacFilter.Slow => "Slow", _ => "Min" };
    public bool Loudness => _state.Loudness;
    public bool Crossfeed => _state.Crossfeed;
    public bool Led => _state.Led;
    public string ProfileName => _state.Profiles.FirstOrDefault(p => p.Id == _state.ActiveProfile)?.Name ?? "None";
    public string MuteCaption => IsMuted ? "Unmute" : "Mute";
    public string OutputTip => IsHeadphones ? "Output: headphones. Switch to speakers" : "Output: speakers. Switch to headphones";
    public bool HasModes => Modes.Count > 0;
    public bool HasProfiles => Profiles.Count > 0;

    // ---- what the user is told once
    public Notice? Notice
    {
        get => _notice;
        private set
        {
            if (!Set(ref _notice, value)) return;
            Raise(nameof(HasNotice));
            Raise(nameof(NoticeIsFailure));
            _noticeTimer.Stop();
            if (value is not null) _noticeTimer.Start();
        }
    }

    public bool HasNotice => _notice is not null;

    /// <summary>What a notice does by itself after a few seconds: it goes. The tests ask for it, instead of sitting through them.</summary>
    internal void EndNotice() => Notice = null;

    public bool NoticeIsFailure => _notice?.Kind == NoticeKind.Failure;

    /// <summary>For the tray menu, which is not bound.</summary>
    public AmpState State => _state;

    public event Action? StateChanged;

    /// <summary>Raised, on the UI thread, with each thing the user is told.</summary>
    public event Action<Notice>? Noticed;

    public void Show(Notice notice)
    {
        Notice = null; // the same words a second time are told a second time
        Notice = notice;
        Noticed?.Invoke(notice);
    }

    /// <summary>
    /// The user has turned to the app: the panel opened, the pointer came onto the widget. The amp
    /// never says when something was changed on its own knob or by another program, so this is
    /// when it is asked. Readings that are still fresh are not asked for again.
    /// </summary>
    public void Attend() => Fire(_amp.Refresh());

    /// <summary>
    /// How the amp is set, asked for now where what is known is no longer fresh. For what is about
    /// to be written down: the amp does not say when its own knob or button was used.
    /// </summary>
    public Task<AmpState> ReadNow() => _amp.Read();

    /// <summary>A click of − or +.</summary>
    public void Turn(double notches)
    {
        Target = null;
        _wheel = 0;
        Fire(_amp.Nudge(notches * StepDb));
    }

    /// <summary>
    /// The wheel: up is louder. A mouse reports whole notches, a touchpad many small fractions of
    /// one, and the amp moves in half decibels, so what is turned is kept until it makes one.
    /// </summary>
    public void Wheel(double notches)
    {
        if (!double.IsFinite(notches) || notches == 0) return;
        if (Math.Sign(notches) != Math.Sign(_wheel)) _wheel = 0;
        _wheel += notches * StepDb;
        var send = Math.Truncate(_wheel * 2) / 2;
        if (send == 0) return;
        _wheel -= send;
        Target = null;
        Fire(_amp.Nudge(send));
    }

    /// <summary>The pointer has let go of the bar or the ring: a rise that is still under way stops where it is.</summary>
    private void EndMove()
    {
        Target = null;
        Fire(_amp.Hold());
    }

    private void MoveTo(double fraction)
    {
        var level = Volume.AtFraction(fraction, Ceiling);
        Target = Volume.Fraction(level, Ceiling);
        Fire(_amp.MoveTo(level));
    }

    private void Apply(AmpState state)
    {
        _state = state;
        // The amp keeps EQ profiles for each output; the ones to choose from are those of the output that is live.
        var profiles = state.Profiles.Where(profile => profile.For is null || profile.For == state.Output).ToList();
        if (!Profiles.Select(p => (p.Id, p.Name)).SequenceEqual(profiles.Select(p => (p.Id, p.Name))))
        {
            Profiles.Clear();
            foreach (var profile in profiles) Profiles.Add(new ProfileItem(profile, new Command(() => Fire(_amp.ActivateProfile(profile.Id)))));
        }
        foreach (var profile in Profiles) profile.IsActive = profile.Id == state.ActiveProfile;
        LightModes();
        if (_target is { } target && Math.Abs(target - Fraction) < 0.004) _target = null; // arrived
        RaiseAll();
        StateChanged?.Invoke();
    }

    /// <summary>Starts something on the amp. It reports its own failures as notices, so nothing is awaited here.</summary>
    private static void Fire(Task task) => task.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}

public sealed class ProfileItem(EqProfile profile, ICommand select) : Observable
{
    private bool _isActive;

    public string Id => profile.Id;

    public string Name => profile.Name;

    public ICommand Select => select;

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }
}

public sealed class ModeItem(Mode mode, string label, ICommand run, ICommand edit, ICommand remove) : Observable
{
    private bool _isActive, _goesBack;

    public Mode Mode => mode;

    public string Name => mode.Name.Trim();

    /// <summary>A mode without a title shows its symbol alone, and larger.</summary>
    public bool HasTitle => ModeText.HasTitle(mode);

    /// <summary>What it goes by where its symbol cannot be shown.</summary>
    public string Label => label;

    public ICommand Run => run;

    public ICommand Edit => edit;

    public ICommand Remove => remove;

    public Geometry? Icon => ModeText.Icon(mode.Symbol);

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    /// <summary>A press now does not set the mode again: it goes back to how the amp was set before modes were picked.</summary>
    public bool GoesBack
    {
        get => _goesBack;
        set
        {
            if (Set(ref _goesBack, value)) Raise(nameof(Hint));
        }
    }

    /// <summary>What hovering over it says when a press does something other than set the mode.</summary>
    public string? Hint => _goesBack ? "Click again to go back to how the amp was set before" : null;
}
