using Avalonia.Headless.XUnit;
using ElementIV.App.ViewModels;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// Sync display: when the app asks the amp to be read every few seconds. What the amp then does
/// with it is in the amp's own tests; one test with the real amp code is in <see cref="RealAmpTests"/>.
/// </summary>
public sealed class SyncDisplayTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "element-iv-tests", Guid.NewGuid().ToString("N"));
    private readonly StubAmp _amp = new();
    private SettingsStore? _store;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } // also when it was never made
    }

    private Shell Started(int syncSeconds, bool widgetShown = true)
    {
        _store = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _store.Update(_ => new Settings { SyncSeconds = syncSeconds, WidgetShown = widgetShown });
        var shell = new Shell(_amp, _store, new FakeStartup(), new Clock());
        shell.Start();
        Rig.Settle();
        return shell;
    }

    /// <summary>What the amp was last asked to do: read every so often, or (null) only when asked.</summary>
    private TimeSpan? Following => _amp.Follows.Count > 0 ? _amp.Follows[^1] : null;

    [AvaloniaFact]
    public void Off_the_amp_is_read_only_when_somebody_asks_whatever_is_on_screen()
    {
        var shell = Started(0);
        Assert.Null(Following);
        shell.View.OpenPanel();
        Rig.Settle();
        Assert.Null(Following);
    }

    [AvaloniaFact]
    public void On_the_amp_is_read_while_the_widget_or_the_panel_is_on_screen_and_not_from_the_tray_alone()
    {
        var shell = Started(5);
        Assert.Equal(TimeSpan.FromSeconds(5), Following);

        shell.View.IsWidgetShown = false; // the app is in the tray only now
        Rig.Settle();
        Assert.Null(Following);

        shell.View.OpenPanel();
        Rig.Settle();
        Assert.Equal(TimeSpan.FromSeconds(5), Following);

        shell.View.IsPanelOpen = false;
        Rig.Settle();
        Assert.Null(Following);

        shell.View.IsWidgetShown = true;
        Rig.Settle();
        Assert.Equal(TimeSpan.FromSeconds(5), Following);
    }

    [AvaloniaFact]
    public void An_app_that_starts_in_the_tray_does_not_read_the_amp_until_a_view_is_opened()
    {
        var shell = Started(2, widgetShown: false);
        Assert.Null(Following);
        shell.View.OpenPanel();
        Rig.Settle();
        Assert.Equal(TimeSpan.FromSeconds(2), Following);
    }

    [AvaloniaFact]
    public void A_choice_in_the_settings_takes_effect_at_once_and_is_kept_for_the_next_start()
    {
        var shell = Started(0);
        using var settings = new SettingsViewModel(shell);
        Assert.True(settings.IsSyncOff);
        var told = new List<string?>();
        settings.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        settings.Sync10.Execute(null);
        Assert.Equal(TimeSpan.FromSeconds(10), Following);
        Assert.Equal((false, false, false, true), (settings.IsSyncOff, settings.IsSync2, settings.IsSync5, settings.IsSync10));
        Assert.Contains(nameof(SettingsViewModel.IsSync10), told); // so the buttons light up as it changes
        Assert.Contains(nameof(SettingsViewModel.IsSyncOff), told);

        var again = new SettingsStore(_store!.FilePath);
        again.Load();
        Assert.Equal(10, again.Current.SyncSeconds);
        Assert.Contains("\"syncSeconds\": 10", File.ReadAllText(_store.FilePath)); // the name the README gives

        settings.SyncOff.Execute(null);
        Assert.Null(Following);
        Assert.True(settings.IsSyncOff);
    }

    [AvaloniaFact]
    public void A_settings_file_cannot_make_the_app_read_the_amp_more_often_than_every_two_seconds()
    {
        Started(1);
        Assert.Equal(TimeSpan.FromSeconds(Shell.FastestSyncSeconds), Following);
    }

    [AvaloniaFact]
    public void A_settings_file_that_says_nothing_about_it_or_something_below_zero_means_off()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "settings.json");
        File.WriteAllText(file, """{ "syncSeconds": -3 }""");
        var store = new SettingsStore(file);
        store.Load();
        Assert.Equal(0, store.Current.SyncSeconds);

        File.WriteAllText(file, """{ "widgetShown": true }""");
        store = new SettingsStore(file);
        store.Load();
        Assert.Equal(0, store.Current.SyncSeconds);
    }
}
