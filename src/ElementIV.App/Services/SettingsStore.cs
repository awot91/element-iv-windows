using System.Text.Json;
using ElementIV.Serial;

namespace ElementIV.App;

/// <summary>
/// Reads and writes the settings file. Nothing here may stop the app: a file that cannot be read
/// is set aside and the defaults are used, and a file that cannot be written is tried again at
/// the next change.
/// </summary>
public sealed class SettingsStore(string path)
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ElementIV", "settings.json");

    public string FilePath => path;

    private readonly object _gate = new(); // the user interface and the amp's own thread both write here

    public Settings Current { get; private set; } = new();

    /// <summary>There was no settings file: the app has not run here before.</summary>
    public bool IsFirstRun { get; private set; }

    public void Load()
    {
        try
        {
            if (!File.Exists(path)) { IsFirstRun = true; return; }
            Current = JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJson.Default.SettingsFile)?.ToSettings() ?? new Settings();
        }
        catch (Exception problem) when (problem is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SetAside();
            Current = new Settings();
        }
    }

    public void Update(Func<Settings, Settings> change)
    {
        lock (_gate)
        {
            var next = change(Current);
            if (next == Current) return;
            Current = next;
            Save();
        }
    }

    /// <summary>Returns when the settings are in the file, or when it is clear that they cannot be written now.</summary>
    public void Save()
    {
        lock (_gate) Write();
    }

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Written beside the file and then moved over it, so a crash or a full disk half way
            // leaves the old settings rather than half of the new ones.
            var draft = path + ".tmp";
            File.WriteAllText(draft, JsonSerializer.Serialize(SettingsFile.From(Current), SettingsJson.Default.SettingsFile));
            File.Move(draft, path, overwrite: true);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Keeps a file that could not be read, in case there was something in it worth having.</summary>
    private void SetAside()
    {
        try { File.Move(path, path + ".unreadable", overwrite: true); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The amp's memory, kept in the settings file with everything else.</summary>
public sealed class SettingsAmpMemory(SettingsStore store) : IAmpMemory
{
    public AmpMemory Load() => store.Current.Amp;

    public void Save(AmpMemory memory) => store.Update(settings => settings with { Amp = memory });
}
