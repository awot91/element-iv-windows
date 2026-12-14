using System.Windows.Input;

namespace ElementIV.App.ViewModels;

/// <summary>The settings window: the limits that keep ears and speakers safe, and how the app starts.</summary>
public sealed class SettingsViewModel : Observable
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
        _amp.StateChanged += () => { Raise(nameof(IsConnected)); Raise(nameof(IsNotFound)); Raise(nameof(IsBusy)); };
        _shell.StartupChanged += () => { Raise(nameof(StartsWithWindows)); Raise(nameof(StartupCaption)); };
    }

    public IReadOnlyList<LimitRow> Headphones { get; }

    public IReadOnlyList<LimitRow> Speakers { get; }

    private Limits Limits
    {
        get => _amp.Limits;
        set => _shell.SetLimits(value);
    }

    public bool CanStartWithWindows => _shell.CanStartWithWindows;

    public bool StartsWithWindows
    {
        get => _shell.StartsWithWindows;
        set => _shell.StartsWithWindows = value;
    }

    public string StartupCaption => StartsWithWindows ? "On" : "Off";

    public ICommand ToggleStartup { get; }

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
