namespace ElementIV;

public enum Output { Headphones, Speakers }

public enum Input { Usb, Optical }

public enum DacFilter { Fast, Slow, MinimumPhase }

/// <summary>Whether the amp can be talked to right now.</summary>
public enum Link
{
    Connecting,
    Connected,
    /// <summary>Switched off, unplugged, or without its serial port.</summary>
    NotFound,
    /// <summary>Another program (JDS Labs Core, the Stream Deck plugin) holds the connection.</summary>
    Busy,
    /// <summary>The port is there but the amp does not answer.</summary>
    NoReply,
}

/// <summary>An EQ profile stored on the amp.</summary>
/// <param name="For">The output it belongs to; the amp keeps one active profile for each. Null: for whichever is live.</param>
public sealed record EqProfile(string Id, string Name, Output? For = null);

/// <summary>
/// Everything the app shows, as last read from the amp. Loudness, crossfeed and mute belong to an
/// output; the values here are those of the output that is live.
/// </summary>
public sealed record AmpState
{
    public Link Link { get; init; } = Link.Connecting;
    public string? Firmware { get; init; }
    public Output Output { get; init; }
    public Input Input { get; init; }
    public double? HeadphonesDb { get; init; }
    public double? SpeakersDb { get; init; }
    public bool Muted { get; init; }
    public bool Loudness { get; init; }
    public bool Crossfeed { get; init; }
    public bool Led { get; init; } = true;
    public DacFilter Filter { get; init; }
    public IReadOnlyList<EqProfile> Profiles { get; init; } = [];
    public string? ActiveProfile { get; init; }

    /// <summary>The level of the output that is live.</summary>
    public double? VolumeDb => LevelOf(Output);

    public double? LevelOf(Output output) => output == Output.Headphones ? HeadphonesDb : SpeakersDb;
}

/// <summary>The limits that keep ears and speakers safe. They are the user's, not the amp's.</summary>
public sealed record Limits
{
    /// <summary>No control of the app raises an output above its ceiling.</summary>
    public double HeadphonesCeilingDb { get; init; } = Volume.LowGainMaxDb;
    public double SpeakersCeilingDb { get; init; } = Volume.LowGainMaxDb;

    /// <summary>The level an output may come on at when it is switched to; null leaves it as it is.</summary>
    public double? HeadphonesStartDb { get; init; } = -40;
    public double? SpeakersStartDb { get; init; }

    public double CeilingOf(Output output) => Math.Min(output == Output.Headphones ? HeadphonesCeilingDb : SpeakersCeilingDb, Volume.MaxDb);

    public double? StartOf(Output output) =>
        (output == Output.Headphones ? HeadphonesStartDb : SpeakersStartDb) is { } cap ? Math.Min(cap, Volume.MaxDb) : null;
}

public enum Switch { Leave, On, Off }

public enum ModeSymbol { Tiles, Game, Music, Pc, Movies, Night }

/// <summary>
/// One way of using the amp, set with one press: any of input, output, EQ profile, volume, loudness,
/// crossfeed and the LED. What a mode leaves open stays as it is.
/// </summary>
public sealed record Mode
{
    public string Name { get; init; } = "";
    public ModeSymbol Symbol { get; init; }
    public Input? Input { get; init; }
    public Output? Output { get; init; }
    public string? ProfileId { get; init; }
    public double? VolumeDb { get; init; }
    public Switch Loudness { get; init; }
    public Switch Crossfeed { get; init; }
    public Switch Led { get; init; }

    public bool IsEmpty => Input is null && Output is null && ProfileId is null && VolumeDb is null
                           && Loudness == Switch.Leave && Crossfeed == Switch.Leave && Led == Switch.Leave;

    /// <summary>
    /// Whether the amp is set the way this mode sets it. The level does not count: that is the
    /// volume control's business, and a mode stays "in use" while the user turns it up or down.
    /// </summary>
    public bool Matches(AmpState state)
    {
        if (IsEmpty || state.Link != Link.Connected) return false;
        return (Input is null || Input == state.Input)
               && (Output is null || Output == state.Output)
               && (ProfileId is null || ProfileId == state.ActiveProfile)
               && Fits(Loudness, state.Loudness) && Fits(Crossfeed, state.Crossfeed) && Fits(Led, state.Led);

        static bool Fits(Switch wanted, bool actual) => wanted == Switch.Leave || (wanted == Switch.On) == actual;
    }
}

public enum NoticeKind { Info, Failure }

/// <summary>Something worth telling the user once: a safety step that was taken, a command that failed.</summary>
public sealed record Notice(NoticeKind Kind, string Title, string Text)
{
    public bool IsFailure => Kind == NoticeKind.Failure;
}
