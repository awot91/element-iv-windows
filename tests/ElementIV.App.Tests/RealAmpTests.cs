using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using ElementIV.App.ViewModels;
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
    private static async Task Until(Func<bool> condition, int milliseconds = 4000, Func<string>? found = null)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.ElapsedMilliseconds < milliseconds) await Task.Delay(5, TestContext.Current.CancellationToken);
        Rig.Settle();
        Assert.True(condition(), $"what was waited for did not happen{(found is null ? "" : $"; found instead: {found()}")}");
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
    public async Task With_sync_display_a_turn_of_the_amps_knob_shows_on_the_widget_without_anybody_pointing_at_it()
    {
        await using var rig = new RealRig(new Settings { SyncSeconds = Shell.FastestSyncSeconds });
        rig.Shell.Start(); // the widget is on screen, and nobody points at it
        await rig.Connect();
        rig.Sim.TurnKnobTo(-47);
        await Until(() => rig.Shell.Amp.Level == Volume.Format(-47), 4000, () => rig.Shell.Amp.Level);
        rig.Sim.PressKnob(); // the amp's own button: the headphones come on
        await Until(() => rig.Shell.Amp.State.Output == Output.Headphones && rig.Shell.Amp.Level == Volume.Format(-40), 4000, () => $"{rig.Shell.Amp.State.Output} {rig.Shell.Amp.Level}");
    }

    [AvaloniaFact]
    public async Task A_mode_made_in_the_editor_sets_the_amp_and_lights_up()
    {
        await using var rig = new RealRig(new Settings { Limits = new Limits { HeadphonesCeilingDb = -30 } });
        await rig.Connect();
        // The editor offers what the amp has, so opening it asks the amp. Its knob was turned since the app last looked.
        await Pause();
        rig.Sim.TurnKnobTo(-47);
        rig.Shell.EditMode();
        await Until(() => rig.Shell.Amp.Level == Volume.Format(-47));
        var window = rig.Shell.ModeEditor!;
        var editor = Assert.IsType<ModeEditorViewModel>(window.DataContext);

        // The amp's own button is pressed and nobody is told: the headphones are live now. Taking over
        // how the amp is set asks the amp first.
        await Pause();
        rig.Sim.PressKnob();
        editor.UseAmp.Execute(null);
        await Until(() => editor.Mode.Output == Output.Headphones);
        Assert.Equal((Input.Usb, "DCA E3 Harman"), (editor.Mode.Input, editor.ProfileCaption));
        rig.Sim.PressKnob(); // and back to the speakers, on USB, with their room profile
        await Pause();
        editor.UseAmp.Execute(null);
        await Until(() => editor.Mode.Output == Output.Speakers);
        Assert.Equal((Input.Usb, "MR5 room"), (editor.Mode.Input, editor.ProfileCaption));
        window.Click(window.Called("Output: Headphones"));
        Assert.Null(editor.Mode.ProfileId); // the room profile is the speakers' own
        Assert.Equal(["DCA E3 Harman", "Aune AR9000"], editor.Profiles.Select(choice => choice.Caption));
        editor.Profiles[1].Pick.Execute(null);
        window.Click(window.Called("Input: Optical"));
        window.Click(window.Called("Volume: set a level"));
        Assert.Equal(-40, editor.Mode.VolumeDb); // where the headphones are
        for (var i = 0; i < 30; i++) editor.VolumeUp.Execute(null);
        Assert.Equal(-30, editor.Mode.VolumeDb); // their ceiling
        editor.Title = "Late";
        window.Click(window.Called("Save"));

        var late = rig.Shell.Amp.Modes[^1];
        Assert.Equal(("Late", false), (late.Label, late.IsActive));
        late.Run.Execute(null);
        await Until(() => late.IsActive);
        Assert.Equal((Headphone, "SPDIF", -30d), (Tree.Text(rig.Sim.Settings, Tree.OutputMode), Tree.Text(rig.Sim.Settings, Tree.InputMode), rig.Sim.Volume[Headphone]));
        Assert.Equal("Aune AR9000", rig.Sim.Profiles.Single(profile => profile is { Type: Headphone, Active: true }).Name);
        Assert.Equal("−30.0", rig.Shell.Amp.Level);
        Assert.Contains("\"name\": \"Late\"", File.ReadAllText(rig.Store.FilePath));
    }

    [AvaloniaFact]
    public async Task A_second_click_on_a_mode_goes_back_and_a_restart_in_between_does_not_lose_the_way()
    {
        await using var rig = new RealRig();
        rig.Sim.Settings["General"]!["Output Mode"] = Headphone; // the user's own setup: headphones on USB at −26
        rig.Sim.Volume[Headphone] = -26;
        await rig.Connect();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        var game = Assert.IsType<StateButton>(panel.Called("Game")); // optical and the speakers
        panel.Click(game);
        await Until(() => game.IsOn && rig.Shell.Amp.Modes[0].GoesBack);
        Assert.Equal((Rca, "SPDIF", -26.0), (rig.Sim.Output, Tree.Text(rig.Sim.Settings, Tree.InputMode), rig.Sim.Volume[Headphone]));
        Assert.Equal("Click again to go back to how the amp was set before", ToolTip.GetTip(game));

        // What there is to go back to is on disk before anybody could need it.
        var onDisk = new SettingsStore(rig.Store.FilePath);
        onDisk.Load();
        var home = Assert.IsType<Home>(onDisk.Current.Amp.Home);
        Assert.Equal((Output.Headphones, Input.Usb, -26.0), (home.Output, home.Input, home.Headphones.LevelDb));
        Assert.Equal(new Mode { Input = Input.Optical, Output = Output.Speakers }, home.Via);

        // The app is closed and started again. The mode is still lit, and a click on it still leads back.
        rig.Shell.Quit();
        await rig.Amp.DisposeAsync();
        var amp = new ElementAmp(rig.Sim, new SettingsAmpMemory(onDisk), Fast);
        var shell = new Shell(amp, onDisk, new FakeStartup(), new Clock());
        try
        {
            amp.Start();
            await Until(() => shell.Amp.IsConnected && shell.Amp.Modes[0] is { IsActive: true, GoesBack: true },
                found: () => $"{amp.State.Link}, input {amp.State.Input}, output {amp.State.Output}, back from {amp.State.BackFrom}; shown: connected {shell.Amp.IsConnected}, lit {shell.Amp.Modes[0].IsActive}, leads back {shell.Amp.Modes[0].GoesBack}");
            var before = rig.Sim.Since(0).Count;
            shell.Amp.Modes[0].Run.Execute(null);
            await Until(() => rig.Sim.Output == Headphone && rig.Sim.Volume[Headphone] == -26 && !shell.Amp.Modes[0].IsActive);
            Assert.Equal("USB", Tree.Text(rig.Sim.Settings, Tree.InputMode));
            var theSwitch = rig.Sim.Since(before).Single(entry => entry.Action == "Update" && Tree.Text(entry.Command["Configuration"], Tree.OutputMode) == Headphone);
            Assert.Equal(-40, theSwitch.Headphone); // they came on no louder than headphones may come on, and were then turned up
            Assert.False(shell.Amp.HasNotice);
            await Until(() => File.ReadAllText(onDisk.FilePath).Contains("\"home\": null"));
        }
        finally
        {
            shell.Quit();
            await amp.DisposeAsync();
        }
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
