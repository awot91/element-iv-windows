using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using ElementIV.Serial;
using ElementIV.Tests.Sim;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// The whole app with the real amp code in it, against the simulated Element IV: a click in a view
/// becomes bytes on a serial port that exists only in memory, and what comes back shows in the view.
/// </summary>
public class RealAmpTests
{
    private const string Headphone = SimElement.Headphone, Rca = SimElement.Rca;

    private static readonly AmpTimings Fast = new()
    {
        Device = new DeviceTimings
        {
            CommandSpacing = TimeSpan.FromMilliseconds(3), ReplyTimeout = TimeSpan.FromMilliseconds(200), IdleClose = TimeSpan.Zero,
            FlushWait = TimeSpan.FromMilliseconds(20), SignalSettle = TimeSpan.FromMilliseconds(1),
            DriverTimeout = TimeSpan.FromMilliseconds(200), OpenTimeout = TimeSpan.FromMilliseconds(500),
        },
        Fresh = TimeSpan.FromMilliseconds(150), JustRead = TimeSpan.FromMilliseconds(30),
        RetryFirst = TimeSpan.FromMilliseconds(40), RetryGoneMax = TimeSpan.FromMilliseconds(80), RetryMax = TimeSpan.FromMilliseconds(120),
        SelfTestDelay = TimeSpan.FromMilliseconds(10), DisconnectGrace = TimeSpan.FromMilliseconds(40),
    };

    private sealed class RealRig : IAsyncDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "element-iv-tests", Guid.NewGuid().ToString("N"));

        public RealRig(Settings? settings = null)
        {
            Store = new SettingsStore(Path.Combine(_folder, "settings.json"));
            // As if the self-test had run on an earlier day, so that the tests need not sit through one.
            Store.Update(_ => (settings ?? new Settings()) with { Amp = new AmpMemory { Capabilities = new Capabilities() }, Modes = Samples.Modes });
            Amp = new ElementAmp(Sim, new SettingsAmpMemory(Store), Fast);
            Shell = new Shell(Amp, Store, new FakeStartup(), new Clock());
        }

        public SimElement Sim { get; } = new();
        public SettingsStore Store { get; }
        public ElementAmp Amp { get; }
        public Shell Shell { get; }

        public async Task Connect()
        {
            Amp.Start();
            await Until(() => Shell.Amp.IsConnected && Shell.Amp.Level != "—" && Shell.Amp.HasProfiles);
        }

        public async ValueTask DisposeAsync()
        {
            Shell.Quit();
            await Amp.DisposeAsync();
            try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Waits while the user interface keeps running: what the amp reports reaches the views between the looks.</summary>
    private static async Task Until(Func<bool> condition, int milliseconds = 4000)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < milliseconds) await Task.Delay(5, TestContext.Current.CancellationToken);
        Rig.Settle();
        Assert.True(condition(), "what was waited for did not happen");
    }

    private static Task Pause() => Task.Delay(Fast.Fresh + TimeSpan.FromMilliseconds(80), TestContext.Current.CancellationToken);

    private static StateButton Labelled(Window window, string text)
    {
        Rig.Settle();
        return window.GetVisualDescendants().OfType<StateButton>().First(button =>
            button.IsEffectivelyVisible && string.Join(" ", button.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)).Contains(text));
    }

    [AvaloniaFact]
    public async Task The_views_show_what_the_amp_has()
    {
        await using var rig = new RealRig();
        var amp = rig.Shell.Amp;
        Assert.Equal("Looking for the amp", amp.Status);
        await rig.Connect();
        Assert.Equal(("Connected", "−30.0", true), (amp.Status, amp.Level, amp.IsSpeakers));
        // The amp keeps profiles for each output; the speakers are live, so theirs are the ones to choose from.
        Assert.Equal(["MR5 room", "Flat"], amp.Profiles.Select(profile => profile.Name));
        Assert.Equal("MR5 room", amp.ProfileName);
        Assert.False(amp.IsSimulated);
    }

    [AvaloniaFact]
    public async Task A_click_on_headphones_turns_them_down_before_they_are_live_and_says_so()
    {
        await using var rig = new RealRig();
        rig.Sim.Volume[Headphone] = -20;
        await rig.Connect();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        panel.Click(Labelled(panel, "Headphones"));
        await Until(() => rig.Shell.Amp.IsHeadphones && rig.Shell.Amp.HasNotice);
        var theSwitch = rig.Sim.Since(0).Single(entry => entry.Action == "Update" && Tree.Text(entry.Command["Configuration"], Tree.OutputMode) == Headphone);
        Assert.Equal(-40, theSwitch.Headphone);
        Assert.Equal("−40.0", rig.Shell.Amp.Level);
        Assert.Equal("Switched to headphones", rig.Shell.Amp.Notice!.Title);
        Assert.True(Labelled(panel, "Headphones").IsOn); // lit now that the amp has said so
        Assert.Equal(["DCA E3 Harman", "Aune AR9000"], rig.Shell.Amp.Profiles.Select(profile => profile.Name)); // and the headphones' own profiles
    }

    [AvaloniaFact]
    public async Task The_wheel_and_the_mute_button_reach_the_amp_and_the_offset_under_the_mute_is_in_the_settings_file()
    {
        await using var rig = new RealRig();
        rig.Sim.Settings["DSP"]![Rca]!["Output Offset"]!["Offset"] = -3;
        await rig.Connect();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        panel.MouseWheel(panel.PointOn(panel.Named<Border>("VolumeBlock")), new Vector(0, -2));
        await Until(() => rig.Sim.Volume[Rca] == -32 && rig.Shell.Amp.Level == "−32.0");

        panel.Click(panel.Called("Mute"));
        await Until(() => rig.Sim.Muted(Rca) && rig.Shell.Amp.IsMuted);
        var onDisk = new SettingsStore(rig.Store.FilePath);
        onDisk.Load();
        Assert.Equal(-3, onDisk.Current.Amp.SpeakersOffsetBeforeMute);
        Assert.Contains("\"speakersOffsetBeforeMute\": -3", File.ReadAllText(rig.Store.FilePath));

        panel.Click(panel.Called("Unmute"));
        await Until(() => !rig.Sim.Muted(Rca) && !rig.Shell.Amp.IsMuted);
        Assert.Equal(-3, rig.Sim.Offset(Rca));
    }

    [AvaloniaFact]
    public async Task An_amp_that_is_off_shows_as_that_and_look_again_finds_it_when_it_is_on()
    {
        await using var rig = new RealRig();
        rig.Sim.Unplug();
        rig.Amp.Start();
        await Until(() => rig.Shell.Amp.IsNotFound);
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        Rig.Settle();
        var lookAgain = panel.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible && button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Look again"));
        rig.Sim.Plug();
        panel.Click(lookAgain);
        await Until(() => rig.Shell.Amp.IsConnected && rig.Shell.Amp.Level == "−30.0");
    }

    [AvaloniaFact]
    public async Task Opening_the_panel_or_pointing_at_the_widget_asks_the_amp_what_has_changed()
    {
        await using var rig = new RealRig(new Settings { WidgetShown = false });
        await rig.Connect();
        await Pause();
        rig.Sim.TurnKnobTo(-44); // on the amp itself; the amp tells nobody
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal("−30.0", rig.Shell.Amp.Level);
        rig.Shell.View.TrayClicked();
        await Until(() => rig.Shell.Amp.Level == "−44.0");
        rig.Shell.View.TrayClicked();

        rig.Shell.View.Float.Execute(null);
        var widget = rig.Shell.Widget!;
        Rig.Settle();
        await Pause();
        rig.Sim.PressKnob(); // and its own button: headphones
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(rig.Shell.Amp.IsSpeakers);
        widget.MouseMove(new Point(60, 30));
        await Until(() => rig.Shell.Amp.IsHeadphones && rig.Shell.Amp.Level == "−40.0");
    }
}
