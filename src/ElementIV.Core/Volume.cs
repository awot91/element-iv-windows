using System.Globalization;

namespace ElementIV;

/// <summary>
/// Arithmetic for volume, kept apart from everything else so it can be tested on its own.
///
/// The amp only knows relative changes (a delta of at most 10 dB per command), so every step is
/// worked out from a level the amp has reported, never from where we think it should be.
/// </summary>
public static class Volume
{
    /// <summary>The amp accepts ±10 dB per command.</summary>
    public const double MaxDeltaDb = 10;
    public const double MinDb = -127.5;
    /// <summary>Top of high gain.</summary>
    public const double MaxDb = 14;
    /// <summary>Anything above this is high gain.</summary>
    public const double LowGainMaxDb = 0;
    /// <summary>Bottom of every bar and ring; below this is effectively silent.</summary>
    public const double FloorDb = -80;
    /// <summary>What an output is offset by while it is muted.</summary>
    public const double MuteOffsetDb = -127.5;
    /// <summary>How far ahead of what is heard upward turns may run.</summary>
    public const double MaxLeadDb = 6;

    /// <summary>To the nearest half decibel; a tie goes up, as in the plugin this was ported from.</summary>
    public static double RoundHalf(double value) => Math.Floor(value * 2 + 0.5) / 2;

    /// <summary>A delta the amp will take in one command: whole half decibels, toward zero, at most ±10 dB.</summary>
    public static double ClampDelta(double delta)
    {
        if (!double.IsFinite(delta)) return 0;
        return Math.Clamp(Math.Truncate(delta * 2) / 2, -MaxDeltaDb, MaxDeltaDb);
    }

    /// <summary>
    /// The next delta to send for a change of <paramref name="want"/> dB, starting from the reported
    /// <paramref name="level"/>. Never raises the level above <paramref name="ceiling"/>; a level that is
    /// already above it (set on the amp itself) is not pulled down either, only turning up does nothing.
    /// 0 = nothing to send.
    /// </summary>
    public static double NextStep(double level, double want, double ceiling)
    {
        if (!double.IsFinite(level) || !double.IsFinite(want)) return 0;
        return ClampDelta(want > 0 ? Math.Min(want, Math.Max(0, ceiling - level)) : Math.Max(want, MinDb - level));
    }

    /// <summary>Where a change of <paramref name="want"/> dB from <paramref name="level"/> ends up: what is shown before the amp has answered.</summary>
    public static double Preview(double level, double want, double ceiling)
    {
        if (!double.IsFinite(level)) return level;
        var goal = want > 0 ? Math.Max(level, Math.Min(level + want, ceiling)) : Math.Max(MinDb, level + want);
        return level + Math.Truncate((goal - level) * 2) / 2;
    }

    /// <summary>
    /// Where upward turns are heading after one more of <paramref name="turn"/> dB. They add up, but
    /// never to more than <see cref="MaxLeadDb"/> above the level that is heard now, and never above
    /// the ceiling: a mouse wheel that spins freely, or a key that repeats, sends turns far faster
    /// than anybody can hear what they do. <paramref name="pending"/> is where earlier turns were
    /// heading, if they have not arrived yet.
    /// </summary>
    public static double RiseTarget(double level, double? pending, double turn, double ceiling)
    {
        if (!double.IsFinite(level)) return level;
        var from = pending is { } ahead && ahead > level ? ahead : level;
        var goal = Math.Min(from + Math.Max(0, double.IsFinite(turn) ? turn : 0), Math.Min(level + MaxLeadDb, ceiling));
        return Math.Max(level, goal);
    }

    /// <summary>
    /// A level somebody typed, or null when it is not a usable one. Levels the app sets on its own are
    /// attenuation, so "45" can only mean −45 dB; taking it literally and clamping it to the ceiling would
    /// jump to the loudest level there is.
    /// </summary>
    public static double? ParseTarget(string? text)
    {
        var cleaned = (text ?? "").Trim().Replace(',', '.').Replace('−', '-');
        var end = 0;
        while (end < cleaned.Length && (char.IsDigit(cleaned[end]) || cleaned[end] == '.' || (end == 0 && cleaned[end] is '-' or '+'))) end++;
        if (!double.TryParse(cleaned.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n)) return null;
        var level = -Math.Abs(RoundHalf(n));
        return level < MinDb ? null : level + 0.0; // + 0.0: no "-0"
    }

    /// <summary>How far along a bar from the floor to <paramref name="top"/> a level sits, 0 to 1.</summary>
    public static double Fraction(double level, double top = LowGainMaxDb)
    {
        if (!double.IsFinite(level) || top <= FloorDb) return 0;
        return Math.Clamp((level - FloorDb) / (top - FloorDb), 0, 1);
    }

    /// <summary>The level at a point along that bar.</summary>
    public static double AtFraction(double fraction, double top = LowGainMaxDb) =>
        RoundHalf(FloorDb + Math.Clamp(fraction, 0, 1) * (top - FloorDb));

    /// <summary>"−32.0", "+3.5", "0.0": one decimal, a real minus sign, a plus above zero.</summary>
    public static string Format(double? level)
    {
        if (level is not { } v || !double.IsFinite(v)) return "—";
        var text = Math.Abs(v).ToString("0.0", CultureInfo.InvariantCulture);
        return v > 0 ? "+" + text : v < 0 ? "−" + text : text;
    }
}
