using Avalonia.Headless.XUnit;
using ElementIV.App.ViewModels;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>The settings file and the settings window.</summary>
public class SettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "element-iv-tests", Guid.NewGuid().ToString("N"));

    private string File_ => Path.Combine(_folder, "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private SettingsStore Loaded()
    {
        var store = new SettingsStore(File_);
        store.Load();
        return store;
    }

    [Fact]
    public void The_first_run_has_the_defaults_and_writes_nothing()
    {
        var store = Loaded();
        Assert.True(store.IsFirstRun);
        Assert.True(store.Current.WidgetShown); // something to see the first time
        Assert.Equal(-40, store.Current.Limits.HeadphonesStartDb);
        Assert.Empty(store.Current.Modes); // modes are the user's own: there are none until one is added
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void Everything_that_is_written_is_read_back()
    {
        var written = new Settings
        {
            WidgetShown = false, Expanded = true, WidgetX = -1200, WidgetY = 340, WidgetWidth = 376, WidgetHeight = 586, PillX = -1100, PillY = 900, ToldAboutTray = true,
            Limits = new Limits { HeadphonesCeilingDb = -12.5, SpeakersCeilingDb = -3, HeadphonesStartDb = null, SpeakersStartDb = -30 },
            Modes = [new Mode { Name = "Late", Symbol = ModeSymbol.Night, Output = Output.Headphones, Input = Input.Optical, ProfileId = "2", VolumeDb = -47.5, Loudness = Switch.On, Crossfeed = Switch.Off }],
            Port = "COM7",
            Amp = new ElementIV.Serial.AmpMemory
            {
                HeadphonesOffsetBeforeMute = -2.5, LedOnMode = "5 MIN STANDBY", TestedFirmware = "2.4.0",
                Capabilities = new ElementIV.Serial.Capabilities { PartialUpdates = false, ValueForm = ElementIV.Serial.ValueForm.Current, Audition = false },
                Home = new Home
                {
                    Output = Output.Headphones, Input = Input.Usb, Led = false,
                    Headphones = new HomeOutput { ProfileId = "1", LevelDb = -27.5, Loudness = true, Crossfeed = false },
                    Speakers = new HomeOutput { LevelDb = -18 },
                    Via = new Mode { Input = Input.Optical, Output = Output.Speakers, ProfileId = "3", VolumeDb = -30, Loudness = Switch.Off, Led = Switch.On },
                    Own = new OwnLevel(Output.Speakers, -18),
                },
            },
        };
        Loaded().Update(_ => written);
        var read = Loaded().Current;
        Assert.Equal(written with { Modes = read.Modes }, read);
        Assert.Equal(written.Modes, read.Modes);
        Assert.Null(read.Limits.HeadphonesStartDb); // "off" is not the same as "not said", which would be −40 again
        Assert.False(Loaded().IsFirstRun);
    }

    [Fact]
    public void The_file_can_be_read_and_edited_by_a_person()
    {
        Loaded().Update(settings => settings with { Expanded = true, Modes = [new Mode { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical }] });
        var text = File.ReadAllText(File_);
        Assert.Contains("\"headphonesCeilingDb\": 0", text);
        Assert.Contains("\"symbol\": \"Game\"", text); // names, not numbers
        Assert.DoesNotContain("isEmpty", text); // nothing that is only worked out
        Assert.Contains("\"speakersStartDb\": null", text); // "off" is written down, so that it is not taken for "not said"

        File.WriteAllText(File_, """
            {
              // comments and a comma too many are what hand-edited files have
              "widgetShown": false,
              "modes": [ { "name": "Desk", "symbol": "Pc", "output": "Speakers", "input": "Usb", "profileId": 2, }, ],
            }
            """);
        var read = Loaded().Current;
        Assert.False(read.WidgetShown);
        // The EQ profile was written as the number it is on the amp; in quotes it would be the same.
        Assert.Equal(new Mode { Name = "Desk", Symbol = ModeSymbol.Pc, Output = Output.Speakers, Input = Input.Usb, ProfileId = "2" }, Assert.Single(read.Modes));
        Assert.Equal(new Limits(), read.Limits); // what the file does not say keeps its default
        Assert.Equal("auto", read.Port);
        Assert.Null(read.Amp.Capabilities); // the self-test has not run: not the same as having found the usual
    }

    [Fact]
    public void What_there_is_to_go_back_to_is_read_as_far_as_it_makes_sense()
    {
        Directory.CreateDirectory(_folder);
        // As the app writes it, here with the profile as the number it is on the amp.
        File.WriteAllText(File_, """
            { "amp": { "home": { "output": "Headphones", "headphones": { "levelDb": -26, "profileId": 1 }, "via": { "input": "Optical", "output": "Speakers" } } } }
            """);
        var home = Assert.IsType<Home>(Loaded().Current.Amp.Home);
        Assert.Equal((Output.Headphones, (Input?)null, -26.0, "1"), (home.Output, home.Input, home.Headphones.LevelDb, home.Headphones.ProfileId));
        Assert.True(home.Speakers.IsEmpty);
        Assert.Equal(new Mode { Input = Input.Optical, Output = Output.Speakers }, home.Via);
        Assert.Null(home.Own);

        // The level the last mode put its own in place of: both halves or nothing.
        const string night = """ "headphones": { "levelDb": -26 }, "via": { "volumeDb": -45, "led": "Off" } """;
        File.WriteAllText(File_, $$"""{ "amp": { "home": { {{night}}, "own": { "output": "Headphones", "levelDb": -26 } } } }""");
        Assert.Equal(new OwnLevel(Output.Headphones, -26), Loaded().Current.Amp.Home!.Own);
        File.WriteAllText(File_, $$"""{ "amp": { "home": { {{night}}, "own": { "levelDb": -26 } } } }""");
        Assert.Null(Loaded().Current.Amp.Home!.Own);
        File.WriteAllText(File_, $$"""{ "amp": { "home": { {{night}}, "own": { "output": "Headphones" } } } }""");
        Assert.Null(Loaded().Current.Amp.Home!.Own);
        Assert.Equal(-26, Loaded().Current.Amp.Home!.Headphones.LevelDb); // the rest of it is read all the same

        // Without the mode it came from there is no telling whether it still applies; with nothing in it there is nothing to do.
        File.WriteAllText(File_, """{ "amp": { "home": { "output": "Headphones" } } }""");
        Assert.Null(Loaded().Current.Amp.Home);
        File.WriteAllText(File_, """{ "amp": { "home": { "via": { "input": "Optical" } } } }""");
        Assert.Null(Loaded().Current.Amp.Home);
        File.WriteAllText(File_, """{ "amp": { "home": { "input": "Usb", "via": { "name": "A mode that sets nothing" } } } }""");
        Assert.Null(Loaded().Current.Amp.Home);
        // A file from before any of this.
        File.WriteAllText(File_, """{ "amp": { "ledOnMode": "ON" } }""");
        Assert.Null(Loaded().Current.Amp.Home);
        Assert.Equal("ON", Loaded().Current.Amp.LedOnMode);
    }

    [Fact]
    public void The_examples_the_preview_came_with_are_not_taken_for_modes_of_the_users_own()
    {
        // What the 0.1.0 preview wrote: its five examples, and no port, which it knew nothing of.
        const string five = """
            { "name": "Game", "symbol": "Game", "input": "Optical", "output": "Speakers", "profileId": null, "volumeDb": null, "loudness": "Leave", "crossfeed": "Leave", "led": "Leave" },
            { "name": "Music", "symbol": "Music", "input": "Usb", "output": "Headphones", "profileId": null, "volumeDb": null, "loudness": "Off", "crossfeed": "Leave", "led": "Leave" },
            { "name": "PC", "symbol": "Pc", "input": "Usb", "output": "Speakers", "profileId": null, "volumeDb": null, "loudness": "Leave", "crossfeed": "Leave", "led": "Leave" },
            { "name": "Movies", "symbol": "Movies", "input": "Optical", "output": "Speakers", "profileId": null, "volumeDb": null, "loudness": "On", "crossfeed": "Leave", "led": "Leave" },
            { "name": "Night", "symbol": "Night", "input": null, "output": "Headphones", "profileId": null, "volumeDb": -45, "loudness": "On", "crossfeed": "Leave", "led": "Off" }
            """;
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File_, $$"""{ "widgetShown": false, "modes": [ {{five}} ] }""");
        var read = Loaded().Current;
        Assert.Empty(read.Modes);
        Assert.False(read.WidgetShown); // the rest of the file counts as before

        // Changed by hand, they are somebody's own.
        File.WriteAllText(File_, $$"""{ "modes": [ {{five.Replace("-45", "-50")}} ] }""");
        Assert.Equal(5, Loaded().Current.Modes.Count);

        // And so are the same five in a file this version wrote: somebody put them there.
        File.WriteAllText(File_, $$"""{ "port": "auto", "modes": [ {{five}} ] }""");
        Assert.Equal(5, Loaded().Current.Modes.Count);
    }

    [Theory]
    [InlineData("{ \"widgetShown\": tru")]
    [InlineData("not json at all")]
    [InlineData("{ \"limits\": { \"headphonesCeilingDb\": \"loud\" } }")]
    [InlineData("")]
    public void A_file_that_cannot_be_read_is_set_aside_and_the_app_starts_anyway(string broken)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(File_, broken);
        var store = Loaded();
        Assert.Equal(new Settings().Limits, store.Current.Limits);
        Assert.Equal(broken, File.ReadAllText(File_ + ".unreadable"));
        store.Update(settings => settings with { Expanded = true });
        Assert.True(Loaded().Current.Expanded);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_to_does_not_stop_the_app()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "in-the-way"), "");
        var store = new SettingsStore(Path.Combine(_folder, "in-the-way", "settings.json")); // a file where the folder should be
        store.Load();
        store.Update(settings => settings with { Expanded = true });
        Assert.True(store.Current.Expanded);
    }

    [AvaloniaFact]
    public void The_limits_are_set_with_steps_and_take_effect_at_once()
    {
        using var rig = new Rig();
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = (SettingsViewModel)rig.Shell.Settings!.DataContext!;
        var (ceiling, start) = (settings.Headphones[0], settings.Headphones[1]);
        Assert.Equal(("0.0 dB", "−40.0 dB"), (ceiling.Value, start.Value));

        ceiling.Up.Execute(null);
        Assert.Equal("0.0 dB", ceiling.Value); // a ceiling cannot be switched off, and it does not go into high gain
        for (var i = 0; i < 10; i++) ceiling.Down.Execute(null);
        Assert.Equal("−10.0 dB", ceiling.Value);
        Assert.Equal(-10, rig.Amp.Limits.HeadphonesCeilingDb);
        Assert.Equal("−10", rig.Shell.Amp.CeilingLabel);

        for (var i = 0; i < 40; i++) start.Up.Execute(null);
        Assert.Equal("0.0 dB", start.Value);
        start.Up.Execute(null);
        Assert.Equal("Off", start.Value); // above the top is off
        Assert.Null(rig.Amp.Limits.HeadphonesStartDb);
        start.Up.Execute(null);
        Assert.Equal("Off", start.Value);
        start.Down.Execute(null);
        Assert.Equal("0.0 dB", start.Value);

        var speakers = settings.Speakers[1];
        Assert.Equal("Off", speakers.Value);
        for (var i = 0; i < 200; i++) speakers.Down.Execute(null);
        Assert.Equal("−80.0 dB", speakers.Value); // and there is a bottom

        var saved = new SettingsStore(rig.Store.FilePath);
        saved.Load();
        Assert.Equal(rig.Amp.Limits, saved.Current.Limits);
    }

    [AvaloniaFact]
    public void Starting_with_windows_is_one_switch_in_two_places()
    {
        using var rig = new Rig();
        var menu = new TrayMenu(rig.Shell, () => { });
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = (SettingsViewModel)rig.Shell.Settings!.DataContext!;
        Assert.Equal((false, "Off"), (settings.StartsWithWindows, settings.StartupCaption));
        settings.ToggleStartup.Execute(null);
        Assert.True(rig.Startup.IsEnabled);
        Assert.True(TrayMenuTests.Item(menu, "Start with Windows").IsChecked);
        TrayMenuTests.Click(TrayMenuTests.Item(menu, "Start with Windows"));
        Assert.False(rig.Startup.IsEnabled);
        Assert.Equal("Off", settings.StartupCaption);
    }

    [AvaloniaFact]
    public void The_preview_can_show_an_amp_that_is_not_there()
    {
        using var rig = new Rig();
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = (SettingsViewModel)rig.Shell.Settings!.DataContext!;
        Assert.True(settings.IsSimulated);
        Assert.True(settings.IsConnected);
        settings.PretendBusy.Execute(null);
        Assert.Equal((false, true), (settings.IsConnected, settings.IsBusy));
        Assert.True(rig.Shell.Amp.IsBusy);
        settings.PretendConnected.Execute(null);
        Assert.True(rig.Shell.Amp.IsConnected);
    }

    [AvaloniaFact]
    public void The_settings_window_is_one_window()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        rig.Shell.View.OpenSettings.Execute(null);
        var window = rig.Shell.Settings!;
        Assert.False(rig.Shell.View.IsPanelOpen); // the panel makes way
        rig.Shell.View.OpenSettings.Execute(null);
        Assert.Same(window, rig.Shell.Settings);
        window.Close();
        Rig.Settle();
        Assert.Null(rig.Shell.Settings);
    }
}
