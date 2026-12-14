namespace ElementIV.App;

/// <summary>
/// What the amp code has to say, next to the settings: when the port was opened and given back,
/// what was changed, what went wrong. A few lines per use, so that a problem with the real amp
/// can be looked at afterwards. It never grows past two files of half a megabyte.
/// </summary>
internal static class AmpLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static bool _started;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "amp.log");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Move(FilePath, FilePath + ".old", overwrite: true);
                var text = $"{DateTime.Now:HH:mm:ss.fff}  {line}{Environment.NewLine}";
                if (!_started)
                {
                    _started = true;
                    text = $"{Environment.NewLine}{DateTime.Now:yyyy-MM-dd}  Element IV {typeof(AmpLog).Assembly.GetName().Version?.ToString(3)} started{Environment.NewLine}{text}";
                }
                File.AppendAllText(FilePath, text);
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
    }
}
