namespace ElementIV;

/// <summary>
/// Everything a mode can change, as it is at one moment. The EQ profile, the level, loudness and
/// crossfeed belong to an output, so there is a set of them for each.
/// </summary>
public sealed record Setup
{
    public Output Output { get; init; }
    public Input Input { get; init; }
    public bool Led { get; init; }
    public OutputSetup Headphones { get; init; } = new();
    public OutputSetup Speakers { get; init; } = new();

    public OutputSetup Of(Output output) => output == Output.Headphones ? Headphones : Speakers;
}

public sealed record OutputSetup
{
    /// <summary>The EQ profile that is active for this output. Null: none, or not known.</summary>
    public string? ProfileId { get; init; }

    /// <summary>Null: not known. The amp is only asked for the level of an output when it matters.</summary>
    public double? LevelDb { get; init; }

    public bool Loudness { get; init; }
    public bool Crossfeed { get; init; }
}

/// <summary>
/// How the amp was set before modes were picked, so that a second press of a mode can go back
/// to it. Only what modes have changed since is in here; everything else is left as it is found.
///
/// It is recorded when a mode is pressed from a setup that no row of modes led to. Going from
/// one mode to the next adds what the next one changes and replaces nothing: the earliest value
/// is the one from before, and that is where a second press goes, however many modes came between.
/// </summary>
public sealed record Home
{
    public Output? Output { get; init; }
    public Input? Input { get; init; }
    public bool? Led { get; init; }
    public HomeOutput Headphones { get; init; } = new();
    public HomeOutput Speakers { get; init; } = new();

    /// <summary>
    /// The mode that was set last, without its name. While the amp is still as that mode left it,
    /// the row of modes goes on. Once it is not, somebody has set something by hand: that is a
    /// setup of its own, and what is in here is no longer where a press should lead.
    /// </summary>
    public Mode? Via { get; init; }

    /// <summary>
    /// The level that the mode set last replaced with its own, and on which output. Null: that
    /// mode has no level of its own, or it found the output at that level. Unlike the rest of
    /// what is in here this is about the last mode only, so the next mode replaces it. It is the
    /// one thing that lets a way back turn up the output that is being listened to: taking back
    /// a "Night at -45 dB" is asked for with the press, where a level from many modes ago is not.
    /// </summary>
    public OwnLevel? Own { get; init; }

    public HomeOutput Of(Output output) => output == ElementIV.Output.Headphones ? Headphones : Speakers;

    /// <summary>Nothing was changed, so there is nothing to go back to.</summary>
    public bool IsEmpty => Output is null && Input is null && Led is null && Headphones.IsEmpty && Speakers.IsEmpty;

    /// <summary>Whether a second press of a mode leads back here: there is something to go back to, and no hand has been on the amp since the last mode.</summary>
    public bool IsAlive(AmpState state, Limits limits) => !IsEmpty && Via is { } via && via.Matches(state, limits);

    /// <summary>
    /// Adds what setting <paramref name="via"/> has changed, from how things were before it to how
    /// they are after it. What is already in here stays: it is older, and so it is from before.
    /// </summary>
    public Home With(Setup before, Setup after, Mode via)
    {
        var switched = after.Output != before.Output;
        return this with
        {
            Output = Output ?? (switched ? before.Output : null),
            Input = Input ?? (after.Input != before.Input ? before.Input : null),
            Led = Led ?? (after.Led != before.Led ? before.Led : null),
            Headphones = Headphones.With(before.Headphones, after.Headphones, left: switched && before.Output == ElementIV.Output.Headphones),
            Speakers = Speakers.With(before.Speakers, after.Speakers, left: switched && before.Output == ElementIV.Output.Speakers),
            Via = via with { Name = "", Symbol = default },
            Own = via.VolumeDb is not null && before.Of(after.Output).LevelDb is { } was && after.Of(after.Output).LevelDb is { } now && now != was
                ? new OwnLevel(after.Output, was)
                : null,
        };
    }
}

/// <summary>The level an output had before a mode put its own in its place.</summary>
public sealed record OwnLevel(Output Output, double LevelDb);

/// <summary>What is remembered of one output.</summary>
public sealed record HomeOutput
{
    public string? ProfileId { get; init; }

    /// <summary>How loud the output was before the modes. On the way back it is a limit, not a goal: nothing is left louder than this.</summary>
    public double? LevelDb { get; init; }

    public bool? Loudness { get; init; }
    public bool? Crossfeed { get; init; }

    public bool IsEmpty => ProfileId is null && LevelDb is null && Loudness is null && Crossfeed is null;

    /// <param name="left">
    /// The output was live and no longer is. Its level has not changed, and is kept all the same:
    /// it is the loudest this output may be when it comes back.
    /// </param>
    public HomeOutput With(OutputSetup before, OutputSetup after, bool left) => this with
    {
        ProfileId = ProfileId ?? (after.ProfileId != before.ProfileId ? before.ProfileId : null),
        LevelDb = LevelDb ?? (before.LevelDb is { } was && (left || (after.LevelDb is { } now && now != was)) ? was : null),
        Loudness = Loudness ?? (after.Loudness != before.Loudness ? before.Loudness : null),
        Crossfeed = Crossfeed ?? (after.Crossfeed != before.Crossfeed ? before.Crossfeed : null),
    };
}
