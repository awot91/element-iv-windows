using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media;

namespace ElementIV.App.ViewModels;

/// <summary>The settings window: the limits that keep ears and speakers safe, the user's modes, and how the app starts.</summary>
public sealed class SettingsViewModel : Observable, IDisposable
{
    private readonly AmpViewModel _amp;
    private readonly Shell _shell;
    private readonly DemoAmp? _demo;

    public SettingsViewModel(Shell shell, DemoAmp? demo = null)
    {
        _shell = shell;
        _amp = shell.Amp;
        _demo = demo;
        Headphones =
        [
            new LimitRow("Ceiling", "No control of this app goes above it.", canBeOff: false,
                () => Limits.HeadphonesCeilingDb, level => Limits = Limits with { HeadphonesCeilingDb = level ?? Volume.LowGainMaxDb }),
            new LimitRow("Level when switched to", "If they are louder, they are turned down to this before they come on.", canBeOff: true,
                () => Limits.HeadphonesStartDb, level => Limits = Limits with { HeadphonesStartDb = level }),
        ];
        Speakers =
        [
            new LimitRow("Ceiling", "No control of this app goes above it.", canBeOff: false,
                () => Limits.SpeakersCeilingDb, level => Limits = Limits with { SpeakersCeilingDb = level ?? Volume.LowGainMaxDb }),
            new LimitRow("Level when switched to", "If they are louder, they are turned down to this before they come on.", canBeOff: true,
                () => Limits.SpeakersStartDb, level => Limits = Limits with { SpeakersStartDb = level }),
        ];
        ToggleStartup = new Command(() => StartsWithWindows = !StartsWithWindows);
        PretendConnected = new Command(() => _ = _demo?.Pretend(Link.Connected));
        PretendNotFound = new Command(() => _ = _demo?.Pretend(Link.NotFound));
        PretendBusy = new Command(() => _ = _demo?.Pretend(Link.Busy));
        AddMode = new Command(() => _shell.EditMode());
        SyncOff = new Command(() => SyncSeconds = 0);
        Sync2 = new Command(() => SyncSeconds = 2);
        Sync5 = new Command(() => SyncSeconds = 5);
        Sync10 = new Command(() => SyncSeconds = 10);
        _amp.StateChanged += OnAmpChanged;
        _shell.StartupChanged += OnStartupChanged;
        _shell.SyncChanged += OnSyncChanged;
        _shell.ModesChanged += ListModes;
        ListModes();
    }

    /// <summary>The window has closed: nothing of the app holds on to this any more.</summary>
    public void Dispose()
    {
        _amp.StateChanged -= OnAmpChanged;
        _shell.StartupChanged -= OnStartupChanged;
        _shell.SyncChanged -= OnSyncChanged;
        _shell.ModesChanged -= ListModes;
    }

    private void OnAmpChanged()
    {
        Raise(nameof(IsConnected));
        Raise(nameof(IsNotFound));
        Raise(nameof(IsBusy));
        foreach (var row in Modes) row.Describe(_amp.State.Profiles); // a profile's name may only now be known
    }

    private void OnStartupChanged()
    {
        Raise(nameof(StartsWithWindows));
        Raise(nameof(StartupCaption));
    }

    private void OnSyncChanged()
    {
        Raise(nameof(SyncSeconds));
        Raise(nameof(IsSyncOff));
        Raise(nameof(IsSync2));
        Raise(nameof(IsSync5));
        Raise(nameof(IsSync10));
    }

    public IReadOnlyList<LimitRow> Headphones { get; }

    public IReadOnlyList<LimitRow> Speakers { get; }

    private Limits Limits
    {
        get => _amp.Limits;
        set => _shell.SetLimits(value);
    }

    // ---- the user's modes

    /// <summary>One line for each mode, in the order of the Modes row.</summary>
    public ObservableCollection<ModeRow> Modes { get; } = [];

    public bool HasModes => Modes.Count > 0;

    public bool HasNoModes => Modes.Count == 0;

    /// <summary>The button under the list. With no modes yet, the one in the empty box is all there is.</summary>
    public bool CanAddAnother => HasModes && _shell.CanAddMode;

    public bool IsFull => !_shell.CanAddMode;

    public string FullText => $"{Shell.MaxModes} modes is the most.";

    public ICommand AddMode { get; }

    private void ListModes()
    {
        var modes = _shell.Modes;
        Modes.Clear();
        for (var place = 0; place < modes.Count; place++) Modes.Add(new ModeRow(_shell, modes[place], place, modes.Count, _amp.State.Profiles));
        Raise(nameof(HasModes));
        Raise(nameof(HasNoModes));
        Raise(nameof(CanAddAnother));
        Raise(nameof(IsFull));
    }

    public bool CanStartWithWindows => _shell.CanStartWithWindows;

    public bool StartsWithWindows
    {
        get => _shell.StartsWithWindows;
        set => _shell.StartsWithWindows = value;
    }

    public string StartupCaption => StartsWithWindows ? "On" : "Off";

    public ICommand ToggleStartup { get; }

    // ---- Sync display: off, or how many seconds apart the amp is read
    public int SyncSeconds
    {
        get => _shell.SyncSeconds;
        set => _shell.SyncSeconds = value;
    }

    public bool IsSyncOff => SyncSeconds <= 0;
    public bool IsSync2 => SyncSeconds == 2;
    public bool IsSync5 => SyncSeconds == 5;
    public bool IsSync10 => SyncSeconds == 10;
    public ICommand SyncOff { get; }
    public ICommand Sync2 { get; }
    public ICommand Sync5 { get; }
    public ICommand Sync10 { get; }

    // ---- only while the amp is the simulated one
    public bool IsSimulated => _demo is not null;
    public bool IsConnected => _amp.State.Link is Link.Connected or Link.Connecting;
    public bool IsNotFound => _amp.State.Link == Link.NotFound;
    public bool IsBusy => _amp.State.Link == Link.Busy;
    public ICommand PretendConnected { get; }
    public ICommand PretendNotFound { get; }
    public ICommand PretendBusy { get; }

    public string About => $"Element IV {typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3)}";
}

/// <summary>One of the user's modes in the list: what it looks like, what it sets, and the buttons to change it and to move it.</summary>
public sealed class ModeRow : Observable
{
    private string _summary = "";

    public ModeRow(Shell shell, Mode mode, int place, int count, IReadOnlyList<EqProfile> profiles)
    {
        Mode = mode;
        Label = ModeText.Label(mode, place);
        (CanMoveUp, CanMoveDown) = (place > 0, place < count - 1);
        Edit = new Command(() => shell.EditMode(place));
        MoveUp = new Command(() => shell.MoveMode(place, -1));
        MoveDown = new Command(() => shell.MoveMode(place, +1));
        Describe(profiles);
    }

    public Mode Mode { get; }

    public Geometry? Icon => ModeText.Icon(Mode.Symbol);

    public bool HasTitle => ModeText.HasTitle(Mode);

    public string Title => HasTitle ? Mode.Name.Trim() : "No title";

    /// <summary>What it goes by for a screen reader, with or without a title.</summary>
    public string Label { get; }

    public string EditName => $"Edit {Label}";

    public string MoveUpName => $"Move {Label} up";

    public string MoveDownName => $"Move {Label} down";

    /// <summary>"Optical · Speakers".</summary>
    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    public ICommand Edit { get; }

    public ICommand MoveUp { get; }

    public ICommand MoveDown { get; }

    public void Describe(IReadOnlyList<EqProfile> profiles) => Summary = ModeText.Short(Mode, profiles);
}

/// <summary>One limit with a − and a + beside it.</summary>
public sealed class LimitRow : Observable
{
    public const double Lowest = -80, Highest = Volume.LowGainMaxDb, Step = 1;

    private readonly Func<double?> _get;

    public LimitRow(string label, string help, bool canBeOff, Func<double?> get, Action<double?> set)
    {
        (Label, Help, _get) = (label, help, get);
        // Off sits above the top of the range: + from the top switches the limit off, − brings it back.
        Up = new Command(() => Change(set, get() is { } level ? (level + Step > Highest ? (canBeOff ? null : Highest) : level + Step) : null));
        Down = new Command(() => Change(set, get() is { } level ? Math.Max(Lowest, level - Step) : Highest));
    }

    public string Label { get; }

    public string Help { get; }

    public string Value => _get() is { } level ? Volume.Format(level) + " dB" : "Off";

    public ICommand Up { get; }

    public ICommand Down { get; }

    private void Change(Action<double?> set, double? level)
    {
        set(level);
        Raise(nameof(Value));
    }
}
