using Avalonia.Media;

namespace ElementIV.App.ViewModels;

/// <summary>
/// What a mode is called and what it does, in words: its name where its symbol cannot be shown,
/// the short line in the list in Settings, and the sentence in the editor.
/// </summary>
public static class ModeText
{
    /// <summary>The symbols a mode can have, in the order the editor offers them. Plain is for a mode that is none of the others.</summary>
    public static IReadOnlyList<ModeSymbol> Symbols { get; } = [ModeSymbol.Game, ModeSymbol.Music, ModeSymbol.Pc, ModeSymbol.Movies, ModeSymbol.Night, ModeSymbol.Tiles];

    public static string SymbolName(ModeSymbol symbol) => symbol switch
    {
        ModeSymbol.Game => "Game",
        ModeSymbol.Music => "Music",
        ModeSymbol.Pc => "PC",
        ModeSymbol.Movies => "Movies",
        ModeSymbol.Night => "Night",
        _ => "Plain",
    };

    /// <summary>The drawing of a symbol, from the app's resources.</summary>
    public static Geometry? Icon(ModeSymbol symbol) =>
        Avalonia.Application.Current is { } app && app.TryGetResource("Icon." + symbol, null, out var found) ? found as Geometry : null;

    public static bool HasTitle(Mode mode) => !string.IsNullOrWhiteSpace(mode.Name);

    /// <summary>
    /// What a mode goes by where there is no room for its symbol: the tray menu, a screen reader.
    /// A mode without a title goes by its symbol, and a plain one by its place in the row.
    /// </summary>
    public static string Label(Mode mode, int place) =>
        HasTitle(mode) ? mode.Name.Trim()
        : mode.Symbol == ModeSymbol.Tiles ? $"Mode {place + 1}"
        : SymbolName(mode.Symbol);

    /// <summary>"Optical · Speakers", "Headphones · −45 dB · Loudness on · LED off": the line of the list in Settings.</summary>
    public static string Short(Mode mode, IReadOnlyList<EqProfile> profiles)
    {
        var parts = new List<string>();
        if (mode.Input is { } input) parts.Add(input == Input.Usb ? "USB" : "Optical");
        if (mode.Output is { } output) parts.Add(output == Output.Headphones ? "Headphones" : "Speakers");
        if (mode.ProfileId is { } id) parts.Add("EQ " + (ProfileName(id, profiles) ?? "profile " + id));
        if (mode.VolumeDb is { } level) parts.Add(Level(level));
        if (mode.Loudness != Switch.Leave) parts.Add("Loudness " + OnOff(mode.Loudness));
        if (mode.Crossfeed != Switch.Leave) parts.Add("Crossfeed " + OnOff(mode.Crossfeed));
        if (mode.Led != Switch.Leave) parts.Add("LED " + OnOff(mode.Led));
        return parts.Count == 0 ? "Sets nothing" : string.Join(" · ", parts);
    }

    /// <summary>"This mode switches to optical input and speakers.": what the editor says under its choices.</summary>
    public static string Sentence(Mode mode, IReadOnlyList<EqProfile> profiles)
    {
        var does = new List<string>();
        var to = new List<string>();
        if (mode.Input is { } input) to.Add(input == Input.Usb ? "USB input" : "optical input");
        if (mode.Output is { } output) to.Add(output == Output.Headphones ? "headphones" : "speakers");
        if (to.Count > 0) does.Add("switches to " + string.Join(" and ", to));
        if (mode.ProfileId is { } id) does.Add(ProfileName(id, profiles) is { } name ? $"picks the EQ profile “{name}”" : $"picks EQ profile {id}");
        if (mode.VolumeDb is { } level) does.Add($"sets the level to {Level(level)}");
        if (mode.Loudness != Switch.Leave) does.Add($"turns loudness {OnOff(mode.Loudness)}");
        if (mode.Crossfeed != Switch.Leave) does.Add($"turns crossfeed {OnOff(mode.Crossfeed)}");
        if (mode.Led != Switch.Leave) does.Add($"turns the LED {OnOff(mode.Led)}");
        return does.Count switch
        {
            0 => "This mode sets nothing yet. Pick at least one thing for it to set.",
            1 => $"This mode {does[0]}.",
            _ => $"This mode {string.Join(", ", does.Take(does.Count - 1))} and {does[^1]}.",
        };
    }

    public static string? ProfileName(string id, IReadOnlyList<EqProfile> profiles) => profiles.FirstOrDefault(profile => profile.Id == id)?.Name;

    /// <summary>"−45 dB", "−45.5 dB".</summary>
    public static string Level(double level) => Volume.Format(level).Replace(".0", "") + " dB";

    private static string OnOff(Switch value) => value == Switch.On ? "on" : "off";
}
