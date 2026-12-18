using System.Text.Json.Serialization;
using ElementIV.Serial;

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

    /// <summary>
    /// How large it was there. The card is not the same height at every start (what the amp has is
    /// not on it yet), and it is the corner nearest a corner of the screen that has to come back
    /// to the same place. That takes the size as well as the top left.
    /// </summary>
    public int? WidgetWidth { get; init; }
    public int? WidgetHeight { get; init; }

    /// <summary>Where the pill goes back to when the widget is collapsed, while that is known.</summary>
    public int? PillX { get; init; }
    public int? PillY { get; init; }

    /// <summary>The note that the app keeps running in the tray has been shown.</summary>
    public bool ToldAboutTray { get; init; }

    public Limits Limits { get; init; } = new();

    /// <summary>The user's own modes. There are none until they add one.</summary>
    public IReadOnlyList<Mode> Modes { get; init; } = [];

    /// <summary>"auto" finds the amp among the serial ports; a port's name (COM7) is taken at its word.</summary>
    public string Port { get; init; } = "auto";

    /// <summary>
    /// Sync display: how many seconds apart the amp is read while the widget or the panel is on
    /// screen. 0 is off, and then the amp is read only when somebody asks (<see cref="IAmp.Follow"/>).
    /// </summary>
    public int SyncSeconds { get; init; }

    /// <summary>What has to be remembered about the amp itself: see <see cref="AmpMemory"/>.</summary>
    public AmpMemory Amp { get; init; } = new();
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

    /// <summary>
    /// The 0.1.0 preview came with five example modes and wrote them into its file with everything
    /// else. Nobody made those, so a file from the preview that holds exactly them is read as
    /// holding none. A file from the preview is one that names no port.
    /// </summary>
    private static readonly Mode[] PreviewExamples =
    [
        new() { Name = "Game", Symbol = ModeSymbol.Game, Input = ElementIV.Input.Optical, Output = ElementIV.Output.Speakers },
        new() { Name = "Music", Symbol = ModeSymbol.Music, Input = ElementIV.Input.Usb, Output = ElementIV.Output.Headphones, Loudness = Switch.Off },
        new() { Name = "PC", Symbol = ModeSymbol.Pc, Input = ElementIV.Input.Usb, Output = ElementIV.Output.Speakers },
        new() { Name = "Movies", Symbol = ModeSymbol.Movies, Input = ElementIV.Input.Optical, Output = ElementIV.Output.Speakers, Loudness = Switch.On },
        new() { Name = "Night", Symbol = ModeSymbol.Night, Output = ElementIV.Output.Headphones, VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off },
    ];

    public bool WidgetShown { get; set; } = Default.WidgetShown;
    public bool Expanded { get; set; } = Default.Expanded;
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }
    public int? WidgetWidth { get; set; }
    public int? WidgetHeight { get; set; }
    public int? PillX { get; set; }
    public int? PillY { get; set; }
    public bool ToldAboutTray { get; set; }
    public LimitsFile? Limits { get; set; }
    public List<ModeFile?>? Modes { get; set; }
    public string? Port { get; set; }
    public int? SyncSeconds { get; set; }
    public AmpFile? Amp { get; set; }

    public static SettingsFile From(Settings settings) => new()
    {
        WidgetShown = settings.WidgetShown, Expanded = settings.Expanded,
        WidgetX = settings.WidgetX, WidgetY = settings.WidgetY, WidgetWidth = settings.WidgetWidth, WidgetHeight = settings.WidgetHeight,
        PillX = settings.PillX, PillY = settings.PillY,
        ToldAboutTray = settings.ToldAboutTray,
        Limits = LimitsFile.From(settings.Limits),
        Modes = [.. settings.Modes.Select(ModeFile.From)],
        Port = settings.Port,
        SyncSeconds = settings.SyncSeconds,
        Amp = AmpFile.From(settings.Amp),
    };

    public Settings ToSettings()
    {
        IReadOnlyList<Mode> modes = Modes is null ? [] : [.. Modes.OfType<ModeFile>().Select(mode => mode.ToMode())];
        if (Port is null && modes.SequenceEqual(PreviewExamples)) modes = [];
        return new()
        {
            WidgetShown = WidgetShown, Expanded = Expanded,
            WidgetX = WidgetX, WidgetY = WidgetY, WidgetWidth = WidgetWidth, WidgetHeight = WidgetHeight,
            PillX = PillX, PillY = PillY,
            ToldAboutTray = ToldAboutTray,
            Limits = (Limits ?? new LimitsFile()).ToLimits(),
            Modes = modes,
            Port = string.IsNullOrWhiteSpace(Port) ? Default.Port : Port.Trim(),
            SyncSeconds = Math.Max(0, SyncSeconds ?? Default.SyncSeconds),
            Amp = (Amp ?? new AmpFile()).ToMemory(),
        };
    }
}

internal sealed class AmpFile
{
    public double? HeadphonesOffsetBeforeMute { get; set; }
    public double? SpeakersOffsetBeforeMute { get; set; }
    public string? LedOnMode { get; set; }
    public string? TestedFirmware { get; set; }
    // What the self-test found. Nothing here: it has not run yet.
    public bool? PartialUpdates { get; set; }
    public ValueForm? ValueForm { get; set; }
    public bool? Audition { get; set; }
    // How the amp was set before modes were picked. Nothing here: nothing to go back to.
    public HomeFile? Home { get; set; }

    public static AmpFile From(AmpMemory memory) => new()
    {
        HeadphonesOffsetBeforeMute = memory.HeadphonesOffsetBeforeMute, SpeakersOffsetBeforeMute = memory.SpeakersOffsetBeforeMute,
        LedOnMode = memory.LedOnMode, TestedFirmware = memory.TestedFirmware,
        PartialUpdates = memory.Capabilities?.PartialUpdates, ValueForm = memory.Capabilities?.ValueForm, Audition = memory.Capabilities?.Audition,
        Home = memory.Home is { } home ? HomeFile.From(home) : null,
    };

    public AmpMemory ToMemory() => new()
    {
        HeadphonesOffsetBeforeMute = HeadphonesOffsetBeforeMute, SpeakersOffsetBeforeMute = SpeakersOffsetBeforeMute,
        LedOnMode = LedOnMode, TestedFirmware = TestedFirmware,
        Capabilities = PartialUpdates is { } partial
            ? new Capabilities { PartialUpdates = partial, ValueForm = ValueForm ?? Serial.ValueForm.Bare, Audition = Audition ?? true }
            : null,
        Home = Home?.ToHome(),
    };
}

internal sealed class HomeFile
{
    public Output? Output { get; set; }
    public Input? Input { get; set; }
    public bool? Led { get; set; }
    public HomeOutputFile? Headphones { get; set; }
    public HomeOutputFile? Speakers { get; set; }
    public ModeFile? Via { get; set; }
    public OwnLevelFile? Own { get; set; }

    public static HomeFile From(Home home) => new()
    {
        Output = home.Output, Input = home.Input, Led = home.Led,
        Headphones = HomeOutputFile.From(home.Headphones), Speakers = HomeOutputFile.From(home.Speakers),
        Via = home.Via is { } via ? ModeFile.From(via) : null,
        Own = home.Own is { } own ? new OwnLevelFile { Output = own.Output, LevelDb = own.LevelDb } : null,
    };

    /// <summary>Null when the file holds nothing that could be gone back to, or does not say after which mode.</summary>
    public Home? ToHome()
    {
        var home = new Home
        {
            Output = Output, Input = Input, Led = Led,
            Headphones = (Headphones ?? new HomeOutputFile()).ToPart(), Speakers = (Speakers ?? new HomeOutputFile()).ToPart(),
            Via = Via?.ToMode() is { IsEmpty: false } via ? via with { Name = "", Symbol = default } : null,
            Own = Own is { Output: { } output, LevelDb: { } level } && double.IsFinite(level) ? new OwnLevel(output, level) : null,
        };
        return home.IsEmpty || home.Via is null ? null : home;
    }
}

/// <summary>The level the mode set last put its own in place of. See <see cref="Home.Own"/>.</summary>
internal sealed class OwnLevelFile
{
    public Output? Output { get; set; }
    public double? LevelDb { get; set; }
}

internal sealed class HomeOutputFile
{
    [JsonConverter(typeof(TextOrNumber))]
    public string? ProfileId { get; set; }
    public double? LevelDb { get; set; }
    public bool? Loudness { get; set; }
    public bool? Crossfeed { get; set; }

    public static HomeOutputFile? From(HomeOutput part) =>
        part.IsEmpty ? null : new() { ProfileId = part.ProfileId, LevelDb = part.LevelDb, Loudness = part.Loudness, Crossfeed = part.Crossfeed };

    public HomeOutput ToPart() => new()
    {
        ProfileId = ProfileId, LevelDb = LevelDb is { } level && double.IsFinite(level) ? level : null, Loudness = Loudness, Crossfeed = Crossfeed,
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
    [JsonConverter(typeof(TextOrNumber))]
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

/// <summary>
/// An EQ profile's ID is a number on the amp and text in the app. Somebody who writes a mode
/// into the file by hand may put either, and a file that cannot be read is set aside whole.
/// </summary>
internal sealed class TextOrNumber : JsonConverter<string?>
{
    public override string? Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options) => reader.TokenType switch
    {
        System.Text.Json.JsonTokenType.String => reader.GetString(),
        System.Text.Json.JsonTokenType.Number when reader.TryGetInt64(out var whole) => whole.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => throw new System.Text.Json.JsonException("An EQ profile's ID is its number on the amp."),
    };

    public override void Write(System.Text.Json.Utf8JsonWriter writer, string? value, System.Text.Json.JsonSerializerOptions options) => writer.WriteStringValue(value);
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
