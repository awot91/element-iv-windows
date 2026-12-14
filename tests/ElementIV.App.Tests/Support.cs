using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>What most tests start from: a connected amp in memory, a settings file of their own, and the app around them.</summary>
internal sealed class Rig : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "element-iv-tests", Guid.NewGuid().ToString("N"));

    public Rig(Settings? settings = null, bool connected = true, bool modes = true)
    {
        Amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero };
        Store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        if (settings is not null) Store.Update(_ => settings);
        // The app comes without modes. Most tests start from somebody who has set some up.
        if (modes && Store.Current.Modes.Count == 0) Store.Update(current => current with { Modes = Samples.Modes });
        Shell = new Shell(Amp, Store, Startup, Clock);
        if (connected) Amp.Start();
        Settle();
    }

    public DemoAmp Amp { get; }

    public SettingsStore Store { get; }

    public FakeStartup Startup { get; } = new();

    public Clock Clock { get; } = new();

    public Shell Shell { get; }

    /// <summary>The same settings file, read by a second run of the app.</summary>
    public Shell Restarted()
    {
        Shell.Quit();
        var store = new SettingsStore(Store.FilePath);
        store.Load();
        var shell = new Shell(new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero }, store, Startup, Clock);
        shell.Start();
        Settle();
        return shell;
    }

    /// <summary>Lets layout, bindings and anything posted to the UI thread happen.</summary>
    public static void Settle() => Dispatcher.UIThread.RunJobs();

    public void Dispose()
    {
        Shell.Quit();
        Settle();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Modes as somebody might have set them up for a PC on USB and a console on optical.</summary>
internal static class Samples
{
    public static IReadOnlyList<Mode> Modes { get; } =
    [
        new() { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Speakers },
        new() { Name = "Music", Symbol = ModeSymbol.Music, Input = Input.Usb, Output = Output.Headphones, Loudness = Switch.Off },
        new() { Name = "PC", Symbol = ModeSymbol.Pc, Input = Input.Usb, Output = Output.Speakers },
        new() { Name = "Movies", Symbol = ModeSymbol.Movies, Input = Input.Optical, Output = Output.Speakers, Loudness = Switch.On },
        new() { Name = "Night", Symbol = ModeSymbol.Night, Output = Output.Headphones, VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off },
    ];
}

internal sealed class FakeStartup : IStartup
{
    public bool IsSupported => true;

    public bool IsEnabled { get; set; }
}

/// <summary>A clock the tests move by hand.</summary>
internal sealed class Clock : TimeProvider
{
    private long _now = 1_000_000;

    public override long TimestampFrequency => 1000; // one tick is a millisecond

    public override long GetTimestamp() => _now;

    public void Pass(int milliseconds) => _now += milliseconds;
}

/// <summary>Pictures of the views as the renderer draws them, for a person to look at.</summary>
internal static class Shots
{
    public static string Folder { get; } = Path.Combine(Root(), "artifacts", "screens");

    public static string Save(TopLevel window, string name, double scale = 2)
    {
        // The screen in memory has nothing behind a see-through window, so the pictures get a desktop of their own.
        if (window is Window { TransparencyLevelHint.Count: > 0 } clear) clear.Background = Brush.Parse("#0E1014");
        window.SetRenderScaling(scale);
        Rig.Settle();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, name + ".png");
        using (var stream = File.Create(file)) frame.Save(stream, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        return file;
    }

    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "ElementIV.slnx"))) return folder.FullName;
        return AppContext.BaseDirectory;
    }
}

/// <summary>Finding a control in a window and using it the way a pointer would.</summary>
internal static class Use
{
    public static T Named<T>(this Window window, string name) where T : Control
    {
        Rig.Settle(); // a window has nothing in it to find before it has been laid out
        return window.GetVisualDescendants().OfType<T>().First(control => control.Name == name && control.IsEffectivelyVisible);
    }

    /// <summary>A button by the name a screen reader would say.</summary>
    public static Button Called(this Window window, string name)
    {
        Rig.Settle();
        return window.GetVisualDescendants().OfType<Button>().First(button => AutomationProperties.GetName(button) == name && button.IsEffectivelyVisible);
    }

    public static Point PointOn(this Window window, Control control, double across = 0.5, double down = 0.5) =>
        control.TranslatePoint(new Point(control.Bounds.Width * across, control.Bounds.Height * down), window)!.Value;

    public static void Click(this Window window, Control control)
    {
        var at = window.PointOn(control);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Rig.Settle();
    }

    public static PixelRect Rect(this Window window) => new(window.Position, PixelSize.FromSize(window.ClientSize, window.DesktopScaling));
}
