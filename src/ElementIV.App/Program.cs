using Avalonia;

namespace ElementIV.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var first = SingleInstance.Claim();
        if (first is null) return 0; // the app is running already and has been told to show itself
        // What goes wrong on another thread, where no "catch" below would see it, is written down too.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception problem) CrashLog.Write(problem, tell: false);
        };
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception problem)
        {
            CrashLog.Write(problem, tell: true);
            return 1;
        }
    }

    // Also what the visual designer looks for.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
