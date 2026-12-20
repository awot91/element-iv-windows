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

    /// <summary>
    /// The mode that was set last, while a press can still lead back from it to how the amp was
    /// set before modes were picked: that is remembered, and nobody has set anything by hand since.
    /// Null: a press of a mode sets it. Which presses lead back is <see cref="Mode.LeadsBack"/>.
    /// </summary>
    public Mode? BackFrom { get; init; }

    public bool CanGoBack => BackFrom is not null;

    /// <summary>
    /// Where the level of the output that is live is going while it rises. Up goes a step at a
    /// time, at a pace that leaves time to let go (<see cref="IAmp.MoveTo"/>); this is where those
    /// steps are heading. Null: nothing is rising.
    /// </summary>
    public double? RisingTo { get; init; }

    /// <summary>The app is talking to the amp right now: its port is open. It is given back after a moment of quiet, unless Sync display keeps it.</summary>
    public bool PortOpen { get; init; }

    /// <summary>
    /// When the amp last answered, while its port is closed: what is shown is how the amp was
    /// then. Null while the port is open, when it answers all the time, and before it ever has.
    /// </summary>
    public DateTimeOffset? ReadAt { get; init; }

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

    public bool IsEmpty => VolumeDb is null && SetsNothingButALevel;

    /// <summary>A mode that is a level and nothing else. Its level is all there is to tell whether it is in use.</summary>
    public bool SetsOnlyALevel => VolumeDb is not null && SetsNothingButALevel;

    private bool SetsNothingButALevel => Input is null && Output is null && ProfileId is null
                                         && Loudness == Switch.Leave && Crossfeed == Switch.Leave && Led == Switch.Leave;

    /// <summary>
    /// Whether the amp is set the way this mode sets it. The level does not count: that is the
    /// volume control's business, and a mode stays "in use" while the user turns it up or down.
    /// The one exception is a mode that sets nothing but a level. It is in use while the output
    /// that is live is at that level, or at its ceiling if the mode asks for more than that.
    /// </summary>
    public bool Matches(AmpState state, Limits? limits = null)
    {
        if (IsEmpty || state.Link != Link.Connected) return false;
        if (SetsOnlyALevel) return LevelIsSo(state, limits);
        return (Input is null || Input == state.Input)
               && (Output is null || Output == state.Output)
               && (ProfileId is null || ProfileId == state.ActiveProfile)
               && Fits(Loudness, state.Loudness) && Fits(Crossfeed, state.Crossfeed) && Fits(Led, state.Led);

        static bool Fits(Switch wanted, bool actual) => wanted == Switch.Leave || (wanted == Switch.On) == actual;
    }

    /// <summary>The output that is live is at this mode's level, or at its ceiling if the mode asks for more than that.</summary>
    private bool LevelIsSo(AmpState state, Limits? limits) =>
        VolumeDb is { } wanted && state.VolumeDb is { } level
        && Math.Abs(level - Math.Min(Volume.RoundHalf(wanted), (limits ?? new Limits()).CeilingOf(state.Output))) < 0.25;

    /// <summary>
    /// Whether a press of this mode goes back instead of setting it: there is something to go
    /// back to, the mode is in use, and a press would find nothing to set.
    ///
    /// A level is the one thing a mode in use can still have to set, because the level does not
    /// count for being in use. Day and Night that differ in nothing but their level are both in
    /// use at once, and a press of Night has to turn it down, not go back. So a mode with a level
    /// leads back only while the output is at that level. The exception is the mode that was set
    /// last: where its level has been turned to since is the volume control's business, and a
    /// second press of it goes back from wherever that is.
    /// </summary>
    public bool LeadsBack(AmpState state, Limits? limits = null) =>
        state.BackFrom is { } last && Matches(state, limits)
        && (VolumeDb is null || this with { Name = "", Symbol = default } == last || LevelIsSo(state, limits));
}

public enum NoticeKind { Info, Failure }

/// <summary>Something worth telling the user once: a safety step that was taken, a command that failed.</summary>
public sealed record Notice(NoticeKind Kind, string Title, string Text)
{
    public bool IsFailure => Kind == NoticeKind.Failure;

    /// <summary>
    /// The level an output was at before it was turned down to come on safely, when that is what
    /// this tells. The widget says it in a few words where the level is shown.
    /// </summary>
    public double? TurnedDownFrom { get; init; }

    /// <summary>What an output being turned down before it went live is told as.</summary>
    public static Notice TurnedDown(Output output, double from, double to) =>
        new(NoticeKind.Info, $"Switched to {(output == Output.Speakers ? "speakers" : "headphones")}",
            $"Their volume was lowered from {Volume.Format(from)} to {Volume.Format(to)} dB before the switch.") { TurnedDownFrom = from };
}
