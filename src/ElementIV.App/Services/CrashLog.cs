using System.Runtime.InteropServices;

namespace ElementIV.App;

/// <summary>
/// A program without a console window that fails has nowhere to say so. This writes down what
/// happened, next to the settings, and on Windows says where.
/// </summary>
internal static class CrashLog
{
    public static string FilePath => Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "crash.log");

    public static void Write(Exception problem, bool tell)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"""
                {DateTimeOffset.Now:u}  Element IV {typeof(CrashLog).Assembly.GetName().Version}  {RuntimeInformation.OSDescription}  {RuntimeInformation.FrameworkDescription}
                {problem}


                """);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException) { }
        if (tell && OperatingSystem.IsWindows())
            _ = MessageBoxW(0, $"Element IV has run into a problem and has to close.\n\nThe details are in\n{FilePath}", "Element IV", 0x10 /* an error, with OK */);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
