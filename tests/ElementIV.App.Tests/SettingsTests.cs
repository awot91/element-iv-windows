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
        Assert.Equal(5, store.Current.Modes.Count);
        Assert.False(File.Exists(File_));
    }

    [Fact]
    public void Everything_that_is_written_is_read_back()
    {
        var written = new Settings
        {
            WidgetShown = false, Expanded = true, WidgetX = -1200, WidgetY = 340, PillX = -1100, PillY = 900, ToldAboutTray = true,
            Limits = new Limits { HeadphonesCeilingDb = -12.5, SpeakersCeilingDb = -3, HeadphonesStartDb = null, SpeakersStartDb = -30 },
            Modes = [new Mode { Name = "Late", Symbol = ModeSymbol.Night, Output = Output.Headphones, Input = Input.Optical, ProfileId = "2", VolumeDb = -47.5, Loudness = Switch.On, Crossfeed = Switch.Off }],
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
        Loaded().Update(settings => settings with { Expanded = true });
        var text = File.ReadAllText(File_);
        Assert.Contains("\"headphonesCeilingDb\": 0", text);
        Assert.Contains("\"symbol\": \"Game\"", text); // names, not numbers
        Assert.DoesNotContain("isEmpty", text); // nothing that is only worked out
        Assert.Contains("\"speakersStartDb\": null", text); // "off" is written down, so that it is not taken for "not said"

        File.WriteAllText(File_, """
            {
              // comments and a comma too many are what hand-edited files have
              "widgetShown": false,
              "modes": [ { "name": "Desk", "symbol": "Pc", "output": "Speakers", "input": "Usb", }, ],
            }
            """);
        var read = Loaded().Current;
        Assert.False(read.WidgetShown);
        Assert.Equal(new Mode { Name = "Desk", Symbol = ModeSymbol.Pc, Output = Output.Speakers, Input = Input.Usb }, Assert.Single(read.Modes));
        Assert.Equal(new Limits(), read.Limits); // what the file does not say keeps its default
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
