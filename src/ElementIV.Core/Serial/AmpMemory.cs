namespace ElementIV.Serial;

/// <summary>
/// The few things about the amp that cannot simply be asked for again and so have to be kept
/// between runs. The offset under a mute matters most: without it, unmuting can only guess 0 dB,
/// which may be louder than the user ever had it.
/// </summary>
public sealed record AmpMemory
{
    /// <summary>The output offset an output had before it was muted.</summary>
    public double? HeadphonesOffsetBeforeMute { get; init; }
    public double? SpeakersOffsetBeforeMute { get; init; }

    /// <summary>Which of its ways of being on the LED had before it was switched off.</summary>
    public string? LedOnMode { get; init; }

    /// <summary>What the self-test found, and the firmware it found it on.</summary>
    public Capabilities? Capabilities { get; init; }
    public string? TestedFirmware { get; init; }

    /// <summary>
    /// How the amp was set before modes were picked, for a second press of a mode to go back to.
    /// Kept between runs: a mode that is on when the app starts can still be switched off.
    /// </summary>
    public Home? Home { get; init; }

    public double? OffsetBeforeMute(string output) => output == ElementDevice.Rca ? SpeakersOffsetBeforeMute : HeadphonesOffsetBeforeMute;

    public AmpMemory WithOffsetBeforeMute(string output, double offset) =>
        output == ElementDevice.Rca ? this with { SpeakersOffsetBeforeMute = offset } : this with { HeadphonesOffsetBeforeMute = offset };
}

/// <summary>Where <see cref="AmpMemory"/> is kept. <see cref="Save"/> returns when it is safe: the amp is muted only after that.</summary>
public interface IAmpMemory
{
    AmpMemory Load();

    void Save(AmpMemory memory);
}

/// <summary>Memory that lasts as long as the program runs: for tests, and for an amp that is only being tried.</summary>
public sealed class VolatileAmpMemory(AmpMemory? start = null) : IAmpMemory
{
    public AmpMemory Value { get; private set; } = start ?? new AmpMemory();

    public int Saves { get; private set; }

    public AmpMemory Load() => Value;

    public void Save(AmpMemory memory)
    {
        Value = memory;
        Saves++;
    }
}
