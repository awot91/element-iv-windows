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

    /// <param name="amp">An amp in memory made for the test; by default one that answers at once and never gives its port back.</param>
    /// <param name="simulated">Whether the views say "Simulated amp", as they do when the app is started with one.</param>
    public Rig(Settings? settings = null, bool connected = true, bool modes = true, Func<Clock, DemoAmp>? amp = null, bool simulated = true)
    {
        Amp = amp?.Invoke(Clock) ?? new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = TimeSpan.Zero, Clock = Clock };
        Store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        if (settings is not null) Store.Update(_ => settings);
        // The app comes without modes. Most tests start from somebody who has set some up.
        if (modes && Store.Current.Modes.Count == 0) Store.Update(current => current with { Modes = Samples.Modes });
        Shell = new Shell(Amp, Store, Startup, Clock, simulated);
        if (connected) Amp.Start();
        Settle();
    }

    public DemoAmp Amp { get; }

    public SettingsStore Store { get; }

    public FakeStartup Startup { get; } = new();

    public Clock Clock { get; } = new();

    public Shell Shell { get; }

    /// <summary>The same settings file, read by a second run of the app, and the amp found again as at a start.</summary>
    public Shell Restarted()
    {
        Shell.Quit();
        var store = new SettingsStore(Store.FilePath);
        store.Load();
        var amp = new DemoAmp { Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = TimeSpan.Zero, Clock = Clock };
        var shell = new Shell(amp, store, Startup, Clock);
        shell.Start();
        amp.Start();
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
    private static readonly DateTimeOffset Start = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);
    private long _now = 1_000_000;

    public override long TimestampFrequency => 1000; // one tick is a millisecond

    public override long GetTimestamp() => _now;

    public override DateTimeOffset GetUtcNow() => Start.AddMilliseconds(_now);

    public void Pass(int milliseconds) => _now += milliseconds;

    public void Pass(TimeSpan time) => Pass((int)time.TotalMilliseconds);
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

    /// <summary>
    /// A window with the list that has dropped down from it. The list is a window of its own, drawn
    /// apart; it is laid onto the picture of the window where it is on the screen.
    /// </summary>
    public static string SaveWithPopup(Window window, string name, double scale = 2)
    {
        if (window is Window { TransparencyLevelHint.Count: > 0 } clear) clear.Background = Brush.Parse("#0E1014");
        window.SetRenderScaling(scale);
        Rig.Settle();
        var popup = window.GetVisualDescendants().OfType<Button>().Select(button => button.Flyout).OfType<Flyout>()
            .First(flyout => flyout.IsOpen).Content as Control;
        Assert.NotNull(popup);
        var root = TopLevel.GetTopLevel(popup)!;
        root.SetRenderScaling(scale);
        Rig.Settle();
        using var under = window.CaptureRenderedFrame()!;
        using var over = root.CaptureRenderedFrame()!;
        var at = root.PointToScreen(new Point(0, 0)) - window.PointToScreen(new Point(0, 0));
        var size = under.PixelSize;
        using var target = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
        {
            // Where an image is drawn from is counted in its own pixels.
            context.DrawImage(under, new Rect(0, 0, size.Width, size.Height), new Rect(0, 0, size.Width, size.Height));
            context.DrawImage(over, new Rect(0, 0, over.PixelSize.Width, over.PixelSize.Height),
                new Rect(at.X * scale, at.Y * scale, over.PixelSize.Width, over.PixelSize.Height));
        }
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, name + ".png");
        using (var stream = File.Create(file)) target.Save(stream, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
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
