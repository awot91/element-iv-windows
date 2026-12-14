using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media;

namespace ElementIV.App.ViewModels;

/// <summary>
/// The window in which a mode is made or changed: how it looks (symbol, title) and what it sets.
/// Everything a mode can set starts on "Leave", so a mode changes only what was picked for it.
/// Nothing here touches the amp; the mode is put into the settings when it is saved.
/// </summary>
public sealed class ModeEditorViewModel : Observable, IDisposable
{
    /// <summary>What fits under a symbol in the row.</summary>
    public const int TitleLength = 14;

    /// <summary>Where "Set a level" starts when the amp cannot be asked how loud it is.</summary>
    public const double StartDb = -40;

    private const double StepDb = 1;

    private readonly Shell _shell;
    private readonly AmpViewModel _amp;
    private readonly Mode? _was;
    private ModeSymbol _symbol;
    private string _title;
    private Output? _output;
    private Input? _input;
    private string? _profileId;
    private double? _volumeDb;
    private Switch _loudness, _crossfeed, _led;

    /// <param name="was">The mode to change; null makes a new one.</param>
    public ModeEditorViewModel(Shell shell, Mode? was)
    {
        (_shell, _amp, _was) = (shell, shell.Amp, was);
        var mode = was ?? new Mode();
        (_symbol, _title, _output, _input, _profileId, _volumeDb) = (mode.Symbol, mode.Name.Trim(), mode.Output, mode.Input, mode.ProfileId, mode.VolumeDb);
        (_loudness, _crossfeed, _led) = (mode.Loudness, mode.Crossfeed, mode.Led);

        Symbols = [.. ModeText.Symbols.Select(symbol => new Choice(ModeText.SymbolName(symbol), () => Symbol = symbol, () => _symbol == symbol) { Icon = ModeText.Icon(symbol), Name = $"Symbol: {ModeText.SymbolName(symbol)}" })];
        OutputRow = new ChoiceRow("Output",
        [
            Leave(() => PickOutput(null), () => _output is null),
            new Choice("Headphones", () => PickOutput(Output.Headphones), () => _output == Output.Headphones),
            new Choice("Speakers", () => PickOutput(Output.Speakers), () => _output == Output.Speakers),
        ]);
        InputRow = new ChoiceRow("Input",
        [
            Leave(() => Change(() => _input = null), () => _input is null),
            new Choice("USB", () => Change(() => _input = Input.Usb), () => _input == Input.Usb),
            new Choice("Optical", () => Change(() => _input = Input.Optical), () => _input == Input.Optical),
        ]);
        LoudnessRow = OnOffRow("Loudness", () => _loudness, value => _loudness = value);
        CrossfeedRow = OnOffRow("Crossfeed", () => _crossfeed, value => _crossfeed = value);
        LedRow = OnOffRow("LED", () => _led, value => _led = value);
        Routing = [OutputRow, InputRow];
        Switches = [LoudnessRow, CrossfeedRow, LedRow];

        LeaveProfile = new Command(() => Change(() => _profileId = null));
        LeaveVolume = new Command(() => Change(() => _volumeDb = null));
        SetVolume = new Command(() => Change(() => _volumeDb ??= Allowed(Volume.RoundHalf(_amp.State.LevelOf(Target) ?? StartDb))));
        VolumeUp = new Command(() => Change(() => _volumeDb = Allowed((Level ?? StartDb) + StepDb)));
        VolumeDown = new Command(() => Change(() => _volumeDb = Allowed((Level ?? StartDb) - StepDb)));
        UseAmp = new Command(async () => await TakeFromAmp()); // a failure in it ends where one in any other button would
        Save = new Command(() =>
        {
            if (!CanSave) return;
            _shell.SaveMode(_was, Mode);
            Done?.Invoke();
        });
        Cancel = new Command(() => Done?.Invoke());
        Delete = new Command(() =>
        {
            if (_was is not null) _shell.RemoveMode(_was);
            Done?.Invoke();
        });
        _amp.StateChanged += OnAmpChanged;
        _amp.LimitsChanged += Sync; // a ceiling moved in Settings while this is open: the level shown may be above it now
        ListProfiles();
        Sync();
    }

    /// <summary>Saved, cancelled or deleted: the window can go.</summary>
    public event Action? Done;

    public void Dispose()
    {
        _amp.StateChanged -= OnAmpChanged;
        _amp.LimitsChanged -= Sync;
    }

    public bool IsExisting => _was is not null;

    public string Heading => IsExisting ? "Edit mode" : "New mode";

    // ---- how it looks

    public IReadOnlyList<Choice> Symbols { get; }

    public ModeSymbol Symbol
    {
        get => _symbol;
        set => Change(() => _symbol = value);
    }

    /// <summary>Optional. A mode without one shows its symbol alone, and larger.</summary>
    public string Title
    {
        get => _title;
        set => Change(() => _title = value is { Length: > TitleLength } ? value[..TitleLength] : value ?? "");
    }

    // ---- what it sets

    public ChoiceRow OutputRow { get; }

    public ChoiceRow InputRow { get; }

    public ChoiceRow LoudnessRow { get; }

    public ChoiceRow CrossfeedRow { get; }

    public ChoiceRow LedRow { get; }

    /// <summary>The rows above the EQ profile and the volume, which are not a choice of three.</summary>
    public IReadOnlyList<ChoiceRow> Routing { get; }

    /// <summary>The rows below them.</summary>
    public IReadOnlyList<ChoiceRow> Switches { get; }

    /// <summary>The EQ profiles to pick from: those of the output the mode ends on. The amp keeps them for each output.</summary>
    public ObservableCollection<Choice> Profiles { get; } = [];

    public bool IsProfileLeft => _profileId is null;

    public bool HasProfile => _profileId is not null;

    public bool CanPickProfile => Profiles.Count > 0;

    public string ProfileCaption =>
        _profileId is { } id ? ModeText.ProfileName(id, _amp.State.Profiles) ?? "Profile " + id
        : CanPickProfile ? "Pick a profile"
        : _amp.IsConnected ? "None on the amp"
        : "Amp not connected";

    public ICommand LeaveProfile { get; }

    public bool IsVolumeLeft => _volumeDb is null;

    public bool HasVolume => _volumeDb is not null;

    public string VolumeText => Level is { } level ? Volume.Format(level) + " dB" : "";

    public ICommand LeaveVolume { get; }

    /// <summary>From "Leave" to a level: the one the amp is at, as long as that is under the ceiling.</summary>
    public ICommand SetVolume { get; }

    public ICommand VolumeUp { get; }

    public ICommand VolumeDown { get; }

    /// <summary>
    /// Fills in how the amp is set right now, which it is asked for first: it may have been set
    /// on its own knob since the app last looked. The level is left out, because it is rarely
    /// part of what a mode is for.
    /// </summary>
    public ICommand UseAmp { get; }

    public bool CanUseAmp => _amp.IsConnected;

    // ---- the result

    /// <summary>The mode as it stands.</summary>
    public Mode Mode => new()
    {
        Name = _title.Trim(),
        Symbol = _symbol,
        Input = _input,
        Output = _output,
        ProfileId = _profileId,
        VolumeDb = Level,
        Loudness = _loudness,
        Crossfeed = _crossfeed,
        Led = _led,
    };

    /// <summary>A mode that sets nothing would be a button that does nothing.</summary>
    public bool CanSave => !Mode.IsEmpty;

    public string Summary => ModeText.Sentence(Mode, _amp.State.Profiles);

    public ICommand Save { get; }

    public ICommand Cancel { get; }

    public ICommand Delete { get; }

    /// <summary>The output the mode's level and EQ profile are for: the one it switches to, or else the one that is live.</summary>
    private Output Target => _output ?? _amp.State.Output;

    private double Ceiling => _amp.Limits.CeilingOf(Target);

    /// <summary>
    /// The level as it is shown and saved: what was set, as far as it is allowed right now. What
    /// was set is kept as it was, so a level cut off by the headphones' ceiling is back when the
    /// mode is switched to the speakers again.
    /// </summary>
    private double? Level => _volumeDb is { } level ? Allowed(level) : null;

    /// <summary>
    /// Never above the ceiling of the output the level is for, never below what the amp goes down
    /// to. This is the one place that says so, and it holds whichever of the three moves: the
    /// level, the mode's output, or the ceiling in Settings. A step is cut off here as well, so
    /// that a press of + at the ceiling leaves nothing behind that could show as a step up later.
    /// </summary>
    private double Allowed(double level) => Math.Max(Volume.FloorDb, Math.Min(level, Ceiling));

    private void PickOutput(Output? output) => Change(() =>
    {
        _output = output;
        ListProfiles();
        // An EQ profile belongs to one output. Without the amp there is no telling which, so it is kept.
        if (_profileId is not null && _amp.State.Profiles.Count > 0 && !_amp.State.Profiles.Any(profile => profile.Id == _profileId && (profile.For is null || profile.For == Target))) _profileId = null;
    });

    private async Task TakeFromAmp()
    {
        var state = await _amp.ReadNow();
        if (state.Link != Link.Connected) return;
        Change(() =>
        {
            (_output, _input) = (state.Output, state.Input);
            ListProfiles(state);
            _profileId = state.ActiveProfile;
            (_loudness, _crossfeed, _led) = (OnOff(state.Loudness), OnOff(state.Crossfeed), OnOff(state.Led));
        });

        static Switch OnOff(bool on) => on ? Switch.On : Switch.Off;
    }

    private void OnAmpChanged()
    {
        ListProfiles();
        Sync();
    }

    private void ListProfiles(AmpState? now = null)
    {
        var state = now ?? _amp.State;
        var target = _output ?? state.Output;
        var profiles = state.Profiles.Where(profile => profile.For is null || profile.For == target).ToList();
        if (Profiles.Select(choice => (choice.Id, choice.Caption)).SequenceEqual(profiles.Select(profile => ((string?)profile.Id, profile.Name)))) return;
        Profiles.Clear();
        foreach (var profile in profiles) Profiles.Add(new Choice(profile.Name, () => Change(() => _profileId = profile.Id), () => _profileId == profile.Id) { Id = profile.Id, Name = $"EQ profile: {profile.Name}" });
    }

    private void Change(Action change)
    {
        change();
        Sync();
    }

    /// <summary>Everything shown is read again from what was picked.</summary>
    private void Sync()
    {
        foreach (var choice in Symbols.Concat(Routing.Concat(Switches).SelectMany(row => row.Choices)).Concat(Profiles)) choice.Refresh();
        RaiseAll();
    }

    private ChoiceRow OnOffRow(string label, Func<Switch> get, Action<Switch> set) => new(label,
    [
        Leave(() => Change(() => set(Switch.Leave)), () => get() == Switch.Leave),
        new Choice("On", () => Change(() => set(Switch.On)), () => get() == Switch.On),
        new Choice("Off", () => Change(() => set(Switch.Off)), () => get() == Switch.Off),
    ]);

    private static Choice Leave(Action pick, Func<bool> isPicked) => new("Leave", pick, isPicked) { IsLeave = true };
}

/// <summary>One of the things a mode can set, and the choices for it; the first is always "Leave".</summary>
public sealed class ChoiceRow
{
    public ChoiceRow(string label, IReadOnlyList<Choice> choices)
    {
        (Label, Choices) = (label, choices);
        foreach (var choice in choices) choice.Name = $"{label}: {choice.Caption}";
    }

    public string Label { get; }

    public IReadOnlyList<Choice> Choices { get; }
}

/// <summary>One choice: a symbol, a value, or "Leave".</summary>
public sealed class Choice(string caption, Action pick, Func<bool> isPicked) : Observable
{
    private bool _isOn = isPicked();

    public string Caption { get; } = caption;

    public Geometry? Icon { get; init; }

    /// <summary>For an EQ profile: its number on the amp.</summary>
    public string? Id { get; init; }

    /// <summary>"Leave" is not something the mode sets, and is drawn as such.</summary>
    public bool IsLeave { get; init; }

    /// <summary>What a screen reader says: the caption alone would be "Leave" five times over.</summary>
    public string Name { get; set; } = caption;

    public bool IsOn
    {
        get => _isOn;
        private set => Set(ref _isOn, value);
    }

    public ICommand Pick { get; } = new Command(pick);

    public void Refresh() => IsOn = isPicked();
}
