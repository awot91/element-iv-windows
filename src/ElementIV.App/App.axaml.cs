using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ElementIV.Serial;

namespace ElementIV.App;

public partial class App : Application
{
    private Tray? _tray;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Only when started as a program. The tests bring up the pieces they need themselves.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) Compose(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The one place that decides which amp, which settings file and which windows there are.</summary>
    private void Compose(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var store = new SettingsStore(SettingsStore.DefaultPath);
        store.Load();
        // The Element IV on its serial port. Started with --simulate, the app drives an amp that
        // exists only in memory instead, for trying it without one.
        IAmp amp = desktop.Args?.Contains("--simulate") == true
            ? new DemoAmp()
            : new ElementAmp(new SystemSerialDriver(), new SettingsAmpMemory(store), log: AmpLog.Write) { Port = store.Current.Port };
        IStartup startup = OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe ? new WindowsStartup(exe) : new NoStartup();
        var shell = new Shell(amp, store, startup);

        _tray = new Tray(shell, quit: () =>
        {
            shell.Quit();
            desktop.TryShutdown();
        });
        TrayIcon.SetIcons(this, [_tray.Icon]);
        desktop.ShutdownRequested += (_, _) => shell.Quit(); // signing out, shutting down
        desktop.Exit += (_, _) =>
        {
            _tray?.Dispose();
            _ = amp.DisposeAsync();
        };
        SingleInstance.ComeForward += () => Dispatcher.UIThread.Post(shell.ComeForward);

        shell.Start();
        amp.Start();
    }
}
