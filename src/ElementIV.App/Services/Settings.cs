using System.Text.Json.Serialization;

namespace ElementIV.App;

/// <summary>What the app remembers between runs. One small file; see <see cref="SettingsStore"/>.</summary>
public sealed record Settings
{
    /// <summary>The floating widget is on screen. False: the app is in the tray only.</summary>
    public bool WidgetShown { get; init; } = true;

    /// <summary>The widget shows everything; false: it is the pill.</summary>
    public bool Expanded { get; init; }

    /// <summary>Where the widget is, in screen pixels, in the form it was left in. Null until it has been placed once.</summary>
    public int? WidgetX { get; init; }
    public int? WidgetY { get; init; }

    /// <summary>Where the pill goes back to when the widget is collapsed, while that is known.</summary>
    public int? PillX { get; init; }
    public int? PillY { get; init; }

    /// <summary>The note that the app keeps running in the tray has been shown.</summary>
    public bool ToldAboutTray { get; init; }

    public Limits Limits { get; init; } = new();

    public IReadOnlyList<Mode> Modes { get; init; } = ExampleModes;

    /// <summary>What the Modes row holds until the user has set up their own.</summary>
    public static IReadOnlyList<Mode> ExampleModes { get; } =
    [
        new() { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Speakers },
        new() { Name = "Music", Symbol = ModeSymbol.Music, Input = Input.Usb, Output = Output.Headphones, Loudness = Switch.Off },
        new() { Name = "PC", Symbol = ModeSymbol.Pc, Input = Input.Usb, Output = Output.Speakers },
        new() { Name = "Movies", Symbol = ModeSymbol.Movies, Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On },
        new() { Name = "Night", Symbol = ModeSymbol.Night, Output = Output.Headphones, VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off },
    ];
}

/// <summary>
/// The settings as they are in the file. A shape of its own, for two reasons. The file is not
/// changed by accident when a type of the app is; and what a file does not say keeps its default:
/// the serializer sets only what it finds, which it can do here because these properties can be
/// set after the object is made. (Given the records above, whose properties can only be set while
/// one is made, it passes "nothing" for whatever is missing: no limits, no modes, and a headphone
/// level of "off" where the default is −40 dB.)
/// </summary>
internal sealed class SettingsFile
{
    private static readonly Settings Default = new();

    public bool WidgetShown { get; set; } = Default.WidgetShown;
    public bool Expanded { get; set; } = Default.Expanded;
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }
    public int? PillX { get; set; }
    public int? PillY { get; set; }
    public bool ToldAboutTray { get; set; }
    public LimitsFile? Limits { get; set; }
    public List<ModeFile?>? Modes { get; set; }

    public static SettingsFile From(Settings settings) => new()
    {
        WidgetShown = settings.WidgetShown, Expanded = settings.Expanded,
        WidgetX = settings.WidgetX, WidgetY = settings.WidgetY, PillX = settings.PillX, PillY = settings.PillY,
        ToldAboutTray = settings.ToldAboutTray,
        Limits = LimitsFile.From(settings.Limits),
        Modes = [.. settings.Modes.Select(ModeFile.From)],
    };

    public Settings ToSettings() => new()
    {
        WidgetShown = WidgetShown, Expanded = Expanded,
        WidgetX = WidgetX, WidgetY = WidgetY, PillX = PillX, PillY = PillY,
        ToldAboutTray = ToldAboutTray,
        Limits = (Limits ?? new LimitsFile()).ToLimits(),
        Modes = Modes is null ? Default.Modes : [.. Modes.OfType<ModeFile>().Select(mode => mode.ToMode())],
    };
}

internal sealed class LimitsFile
{
    private static readonly Limits Default = new();

    public double HeadphonesCeilingDb { get; set; } = Default.HeadphonesCeilingDb;
    public double SpeakersCeilingDb { get; set; } = Default.SpeakersCeilingDb;
    public double? HeadphonesStartDb { get; set; } = Default.HeadphonesStartDb;
    public double? SpeakersStartDb { get; set; } = Default.SpeakersStartDb;

    public static LimitsFile From(Limits limits) => new()
    {
        HeadphonesCeilingDb = limits.HeadphonesCeilingDb, SpeakersCeilingDb = limits.SpeakersCeilingDb,
        HeadphonesStartDb = limits.HeadphonesStartDb, SpeakersStartDb = limits.SpeakersStartDb,
    };

    public Limits ToLimits() => new()
    {
        HeadphonesCeilingDb = HeadphonesCeilingDb, SpeakersCeilingDb = SpeakersCeilingDb,
        HeadphonesStartDb = HeadphonesStartDb, SpeakersStartDb = SpeakersStartDb,
    };
}

internal sealed class ModeFile
{
    public string? Name { get; set; }
    public ModeSymbol Symbol { get; set; }
    public Input? Input { get; set; }
    public Output? Output { get; set; }
    public string? ProfileId { get; set; }
    public double? VolumeDb { get; set; }
    public Switch Loudness { get; set; }
    public Switch Crossfeed { get; set; }
    public Switch Led { get; set; }

    public static ModeFile From(Mode mode) => new()
    {
        Name = mode.Name, Symbol = mode.Symbol, Input = mode.Input, Output = mode.Output, ProfileId = mode.ProfileId,
        VolumeDb = mode.VolumeDb, Loudness = mode.Loudness, Crossfeed = mode.Crossfeed, Led = mode.Led,
    };

    public Mode ToMode() => new()
    {
        Name = Name ?? "", Symbol = Symbol, Input = Input, Output = Output, ProfileId = ProfileId,
        VolumeDb = VolumeDb, Loudness = Loudness, Crossfeed = Crossfeed, Led = Led,
    };
}

// Written out by the compiler rather than found by reflection at run time, which keeps the app
// small enough to trim and to compile ahead of time.
[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(SettingsFile))]
internal sealed partial class SettingsJson : JsonSerializerContext;
