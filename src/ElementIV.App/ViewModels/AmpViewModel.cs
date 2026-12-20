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
    /// <summary>One click of the − and + buttons, one notch of the wheel.</summary>
    public const double StepDb = 1;

    private static readonly TimeSpan NoticeStays = TimeSpan.FromSeconds(5);

    /// <summary>How long "turned down from" is said where the level is shown. In the pill it takes the bar's place meanwhile.</summary>
    public static readonly TimeSpan NoteStays = TimeSpan.FromSeconds(4);

    /// <summary>How often "updated 3 min ago" is worked out again.</summary>
    private static readonly TimeSpan AgeTick = TimeSpan.FromSeconds(20);

    private readonly IAmp _amp;
    private readonly bool _simulated;
    private readonly TimeProvider _clock;
    private readonly DispatcherTimer _noticeTimer = new() { Interval = NoticeStays };
    private readonly DispatcherTimer _noteTimer = new() { Interval = NoteStays };
    private readonly DispatcherTimer _ageTimer = new() { Interval = AgeTick };
    private AmpState _state;
    private Notice? _notice;
    private double? _asked; // the level the pointer asks for while it is held on the ring or the bar
    private double? _turnedDownFrom; // an output came on turned down from this level, a moment ago
    private double _wheel; // what the wheel has turned that has not made half a decibel yet

    /// <param name="simulated">The amp is the one in memory; the views say so instead of "Connected".</param>
    /// <param name="clock">What "updated 3 min ago" is measured with.</param>
    public AmpViewModel(IAmp amp, IEnumerable<Mode> modes, bool simulated = false, TimeProvider? clock = null)
    {
        _amp = amp;
        _simulated = simulated;
        _clock = clock ?? TimeProvider.System;
        _state = amp.State;
        SetModes([.. modes]);
        amp.Changed += state => OnUi(() => Apply(state));
        amp.Noticed += notice => OnUi(() => Show(notice));
        _noticeTimer.Tick += (_, _) => EndNotice();
        _noteTimer.Tick += (_, _) => EndNote();
        _ageTimer.Tick += (_, _) => RaiseAge();
        _ageTimer.Start();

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
        ToggleLoudness = new Command(() => Fire(_amp.SetLoudness(!_state.Loudness)));
        ToggleCrossfeed = new Command(() => Fire(_amp.SetCrossfeed(!_state.Crossfeed)));
        ToggleLed = new Command(() => Fire(_amp.SetLed(!_state.Led)));
        PreviousProfile = new Command(() => StepProfile(-1));
        NextProfile = new Command(() => StepProfile(1));
        DismissNote = new Command(EndNote);
        Filters = [.. new[] { DacFilter.Fast, DacFilter.Slow, DacFilter.MinimumPhase }.Select(filter =>
            new FilterItem(filter, FilterText(filter), new Command(() => Fire(_amp.Select(filter)))))];
        Apply(_state);
    }

    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    /// <summary>The DAC filters the amp has, for the list under "Filter".</summary>
    public IReadOnlyList<FilterItem> Filters { get; }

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
        Raise(nameof(ModeColumns));
        ModesChanged?.Invoke();
    }

    /// <summary>
    /// Which modes are in use, and for which of them a click leads back to how the amp was set
    /// before modes were picked.
    /// </summary>
    private void LightModes()
    {
        // While the amp cannot be reached, how it was set stays in view, and so do the modes it was set by.
        var shown = IsOut && _state.VolumeDb is not null ? _state with { Link = Link.Connected } : _state;
        // The state was put together with the limits of its time. A ceiling moved since can take the
        // mode that was set last out of use, and then nothing leads back from it any more.
        var state = shown.BackFrom is { } last && !last.Matches(shown, _amp.Limits) ? shown with { BackFrom = null } : shown;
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
    public ICommand ToggleLoudness { get; }
    public ICommand ToggleCrossfeed { get; }
    public ICommand ToggleLed { get; }
    public ICommand PreviousProfile { get; }
    public ICommand NextProfile { get; }
    /// <summary>The pointer has come onto "turned down from" in the pill: the bar comes back.</summary>
    public ICommand DismissNote { get; }

    // ---- the connection
    public bool IsConnected => _state.Link == Link.Connected;
    public bool IsNotFound => _state.Link == Link.NotFound;
    public bool IsBusy => _state.Link == Link.Busy;
    /// <summary>The amp cannot be reached: what is shown is how it was last, and the controls stand back.</summary>
    public bool IsOut => _state.Link is Link.NotFound or Link.Busy or Link.NoReply;

    /// <summary>
    /// Beside the name: "Connected" while the app is talking to the amp, "Updated just now" once
    /// it has given the port back, and why there is no amp when there is none.
    /// </summary>
    public string Status => _state.Link switch
    {
        Link.Connected when _simulated => "Simulated amp",
        Link.Connected when !_state.PortOpen && Age(_state.ReadAt) is { } age => "Updated " + age,
        Link.Connected => "Connected",
        Link.Connecting => "Looking for the amp",
        Link.NotFound => "Not found",
        Link.Busy => "In use by another app",
        _ => "Not answering",
    };

    /// <summary>The dot beside the name is filled: the amp is being talked to right now.</summary>
    public bool IsTalking => IsConnected && (_state.PortOpen || _simulated);

    /// <summary>The dot is a ring: the amp is there, and the port has been given back until it is needed.</summary>
    public bool IsResting => IsConnected && !IsTalking;

    public bool IsSimulated => _simulated;

    /// <summary>What hovering over the status says while the amp cannot be reached.</summary>
    public string? StatusTip => IsOut ? OutText : null;

    public string OutText => _state.Link switch
    {
        Link.NotFound => "Is it switched on and plugged in by USB? The app keeps looking.",
        Link.Busy => "Only one app can talk to the amp at a time. Close JDS Labs Core or the Stream Deck app and the app reconnects by itself.",
        Link.NoReply => "It is connected but silent. Switching it off and on usually helps.",
        _ => "",
    };

    /// <summary>In a few words, under the level, for when no level was ever read.</summary>
    private string OutHint => _state.Link switch
    {
        Link.NotFound => "switched on and plugged in?",
        Link.Busy => "close JDS Labs Core to connect",
        _ => "try switching it off and on",
    };

    /// <summary>"just now", "4 min ago", "2 h ago": how long ago, the way a person says it.</summary>
    public static string Ago(TimeSpan time) =>
        time < TimeSpan.FromMinutes(1) ? "just now"
        : time < TimeSpan.FromHours(1) ? $"{(int)time.TotalMinutes} min ago"
        : time < TimeSpan.FromDays(2) ? $"{(int)time.TotalHours} h ago"
        : $"{(int)time.TotalDays} days ago";

    private string? Age(DateTimeOffset? at) => at is { } then ? Ago(_clock.GetUtcNow() - then) : null;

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

    /// <summary>The end of the ring and the bar: 0 dB, or the ceiling where that is higher.</summary>
    public double ScaleTop => Math.Max(Volume.LowGainMaxDb, Ceiling);

    public double CeilingDb => Ceiling;

    /// <summary>Where the ceiling is along the ring and the bar, 0 to 1. Beyond it nothing can be set.</summary>
    public double CeilingFraction => Volume.Fraction(Ceiling, ScaleTop);

    public double Fraction => _state.VolumeDb is { } level ? Volume.Fraction(level, ScaleTop) : 0;

    /// <summary>
    /// Where the level is going while it is on its way: where the pointer asks it to go, or where
    /// a rise is heading. Null once it is there.
    /// </summary>
    public double? Heading
    {
        get
        {
            if (_state.VolumeDb is not { } level || IsOut) return null;
            return (_asked ?? _state.RisingTo) is { } going && Math.Abs(going - level) >= 0.25 ? going : null;
        }
    }

    public double? HeadingFraction => Heading is { } going ? Volume.Fraction(going, ScaleTop) : null;

    /// <summary>On its way up: the ring shows what is heard bright and where it is going dim.</summary>
    public bool IsRising => !IsMuted && Heading > _state.VolumeDb;

    public bool IsMuted => _state.Muted;

    /// <summary>The level is drawn in grey: muted, or as it was when the amp could last be reached.</summary>
    public bool IsLevelDim => IsMuted || IsOut;

    /// <summary>
    /// The line under the level, when there is something to say about it: muted, rising to where,
    /// turned down from where, or how old it is while the amp cannot be reached.
    /// </summary>
    public string? Note =>
        IsOut ? (_state.VolumeDb is not null && Age(_state.ReadAt) is { } age ? "last updated " + age : OutHint)
        : !IsConnected ? null
        : IsMuted ? "muted"
        : IsRising ? "rising to " + Volume.Format(Heading)
        : _turnedDownFrom is { } from ? "turned down from " + Volume.Format(from)
        : null;

    /// <summary>The note is about a rise, which is drawn in the accent like the rise itself.</summary>
    public bool IsNoteLit => IsConnected && IsRising;

    /// <summary>
    /// In the pill, in place of the bar for a few seconds: why the level just went down. Shorter
    /// than under the dial, for the room the bar leaves.
    /// </summary>
    public string? PillNote => IsConnected && _turnedDownFrom is { } from ? "Lowered from " + Volume.Format(from) : null;

    public bool HasPillNote => PillNote is not null;

    /// <summary>The pill shows its bar: not while it says why the level went down, nor while there is no amp.</summary>
    public bool ShowsBar => !IsOut && !HasPillNote;

    // ---- what is switched
    public bool IsHeadphones => _state.Output == Output.Headphones;
    public bool IsSpeakers => _state.Output == Output.Speakers;
    public string OutputName => IsHeadphones ? "Headphones" : "Speakers";

    /// <summary>The level of the headphones while the speakers are live, beside their switch; empty otherwise.</summary>
    public string HeadphonesIdle => IsHeadphones || _state.HeadphonesDb is null ? "" : Volume.Format(_state.HeadphonesDb);

    public string SpeakersIdle => IsSpeakers || _state.SpeakersDb is null ? "" : Volume.Format(_state.SpeakersDb);

    public bool IsUsb => _state.Input == Input.Usb;
    public bool IsOptical => _state.Input == Input.Optical;
    public string FilterName => FilterText(_state.Filter);
    public bool Loudness => _state.Loudness;
    public bool Crossfeed => _state.Crossfeed;
    public bool Led => _state.Led;
    public string ProfileName => _state.Profiles.FirstOrDefault(p => p.Id == _state.ActiveProfile)?.Name ?? "None";
    public string MuteCaption => IsMuted ? "Unmute" : "Mute";
    public string OutputTip => IsHeadphones ? "Output: headphones. Switch to speakers" : "Output: speakers. Switch to headphones";
    public bool HasModes => Modes.Count > 0;

    /// <summary>Modes sit five to a row; fewer have the row to themselves.</summary>
    public int ModeColumns => Math.Clamp(Modes.Count, 1, 5);

    public bool HasProfiles => Profiles.Count > 0;

    /// <summary>"Fast", "Slow", "Min phase".</summary>
    public static string FilterText(DacFilter filter) => filter switch
    {
        DacFilter.Slow => "Slow",
        DacFilter.MinimumPhase => "Min phase",
        _ => "Fast",
    };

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

    /// <summary>What "turned down from" does by itself after a few seconds: it goes.</summary>
    internal void EndNote()
    {
        _noteTimer.Stop();
        if (_turnedDownFrom is null) return;
        _turnedDownFrom = null;
        RaiseNotes();
    }

    public bool NoticeIsFailure => _notice?.Kind == NoticeKind.Failure;

    /// <summary>For the tray menu, which is not bound.</summary>
    public AmpState State => _state;

    public event Action? StateChanged;

    /// <summary>Raised, on the UI thread, with each thing the user is told.</summary>
    public event Action<Notice>? Noticed;

    public void Show(Notice notice)
    {
        if (notice.TurnedDownFrom is { } from)
        {
            // Said in a few words where the level is shown, which is where the user looks for it.
            _turnedDownFrom = from;
            _noteTimer.Stop();
            _noteTimer.Start();
            RaiseNotes();
        }
        else
        {
            Notice = null; // the same words a second time are told a second time
            Notice = notice;
        }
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
        _asked = null;
        _wheel = 0;
        EndNote();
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
        _asked = null;
        EndNote();
        Fire(_amp.Nudge(send));
    }

    /// <summary>The pointer has let go of the bar or the ring: a rise that is still under way stops where it is.</summary>
    private void EndMove()
    {
        _asked = null;
        RaiseLevel();
        Fire(_amp.Hold());
    }

    /// <summary>The pointer asks for the level at a point of the ring or the bar; nothing past the ceiling.</summary>
    private void MoveTo(double fraction)
    {
        var level = Math.Min(Volume.AtFraction(fraction, ScaleTop), Ceiling);
        _asked = level;
        EndNote();
        RaiseLevel();
        Fire(_amp.MoveTo(level));
    }

    /// <summary>The next EQ profile of the output that is live, or the one before; round from the last to the first.</summary>
    private void StepProfile(int by)
    {
        if (Profiles.Count == 0) return;
        var at = Profiles.ToList().FindIndex(profile => profile.IsActive);
        var next = at < 0 ? (by > 0 ? 0 : Profiles.Count - 1) : ((at + by) % Profiles.Count + Profiles.Count) % Profiles.Count;
        if (next != at) Fire(_amp.ActivateProfile(Profiles[next].Id));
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
        foreach (var filter in Filters) filter.IsActive = filter.Filter == state.Filter;
        LightModes();
        if (_asked is { } asked && state.VolumeDb is { } level && Math.Abs(asked - level) < 0.25) _asked = null; // arrived
        RaiseAll();
        StateChanged?.Invoke();
    }

    private void RaiseLevel()
    {
        Raise(nameof(Heading));
        Raise(nameof(HeadingFraction));
        Raise(nameof(IsRising));
        Raise(nameof(Note));
        Raise(nameof(IsNoteLit));
    }

    private void RaiseNotes()
    {
        Raise(nameof(Note));
        Raise(nameof(PillNote));
        Raise(nameof(HasPillNote));
        Raise(nameof(ShowsBar));
    }

    /// <summary>"Updated just now" becomes "updated 1 min ago" without anything happening.</summary>
    private void RaiseAge()
    {
        if (_state.PortOpen) return;
        Raise(nameof(Status));
        Raise(nameof(Note));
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

/// <summary>A DAC filter in the list under "Filter".</summary>
public sealed class FilterItem(DacFilter filter, string name, ICommand select) : Observable
{
    private bool _isActive;

    public DacFilter Filter => filter;

    public string Name => name;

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
