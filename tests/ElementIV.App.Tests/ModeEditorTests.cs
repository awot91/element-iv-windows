using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using ElementIV.App.ViewModels;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// Modes are the user's own: made in the editor, listed in Settings, shown in the panel, the widget
/// and the tray menu. These tests use the app the way a person would, by its buttons.
/// </summary>
public class ModeEditorTests
{
    private static ModeEditorViewModel Editor(Shell shell) => Assert.IsType<ModeEditorViewModel>(shell.ModeEditor?.DataContext);

    private static void Press(Window window, string name) => window.Click(window.Called(name));

    /// <summary>The modes a window shows, by what a screen reader would call them, in their order.</summary>
    private static List<string?> ModeTiles(Window window)
    {
        Rig.Settle();
        return [.. window.GetVisualDescendants().OfType<StateButton>().Where(button => button.DataContext is ModeItem && button.IsEffectivelyVisible).Select(AutomationProperties.GetName)];
    }

    // ---- What a mode is called and what it does, in words

    [Fact]
    public void What_a_mode_sets_is_said_in_a_short_line_and_in_a_sentence()
    {
        IReadOnlyList<EqProfile> profiles = [new("1", "Flat"), new("2", "Bass")];
        var game = new Mode { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Speakers };
        Assert.Equal("Optical · Speakers", ModeText.Short(game, profiles));
        Assert.Equal("This mode switches to optical input and speakers.", ModeText.Sentence(game, profiles));

        var night = new Mode { Output = Output.Headphones, VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off };
        Assert.Equal("Headphones · −45 dB · Loudness on · LED off", ModeText.Short(night, profiles));
        Assert.Equal("This mode switches to headphones, sets the level to −45 dB, turns loudness on and turns the LED off.", ModeText.Sentence(night, profiles));

        var one = new Mode { ProfileId = "2" };
        Assert.Equal("EQ Bass", ModeText.Short(one, profiles));
        Assert.Equal("This mode picks the EQ profile “Bass”.", ModeText.Sentence(one, profiles));
        // The amp is away, so the profile has only its number.
        Assert.Equal("EQ profile 2", ModeText.Short(one, []));
        Assert.Equal("This mode picks EQ profile 2.", ModeText.Sentence(one, []));

        var half = new Mode { Input = Input.Usb, VolumeDb = -12.5, Crossfeed = Switch.Off };
        Assert.Equal("USB · −12.5 dB · Crossfeed off", ModeText.Short(half, profiles));
        Assert.Equal("This mode switches to USB input, sets the level to −12.5 dB and turns crossfeed off.", ModeText.Sentence(half, profiles));

        Assert.Equal("Sets nothing", ModeText.Short(new Mode { Name = "Empty" }, profiles));
        Assert.StartsWith("This mode sets nothing yet.", ModeText.Sentence(new Mode(), profiles));
    }

    [Fact]
    public void A_mode_without_a_title_goes_by_its_symbol()
    {
        Assert.Equal("Desk", ModeText.Label(new Mode { Name = " Desk ", Symbol = ModeSymbol.Pc }, 0));
        Assert.Equal("PC", ModeText.Label(new Mode { Symbol = ModeSymbol.Pc }, 0));
        Assert.Equal("Night", ModeText.Label(new Mode { Name = "  ", Symbol = ModeSymbol.Night }, 3));
        Assert.Equal("Mode 3", ModeText.Label(new Mode { Symbol = ModeSymbol.Tiles }, 2)); // a plain one, by its place in the row
    }

    // ---- Making one

    [AvaloniaFact]
    public void A_new_mode_starts_with_nothing_set_and_cannot_be_saved()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var window = rig.Shell.ModeEditor!;
        var editor = Editor(rig.Shell);
        Assert.Equal("New mode", window.Title);
        Assert.False(editor.IsExisting);

        Assert.All(editor.Routing.Concat(editor.Switches), row => Assert.True(row.Choices[0].IsLeave && row.Choices[0].IsOn && !row.Choices.Skip(1).Any(choice => choice.IsOn)));
        Assert.True(editor.IsProfileLeft && editor.IsVolumeLeft);
        Assert.True(editor.Mode.IsEmpty);
        Assert.StartsWith("This mode sets nothing yet.", editor.Summary);

        // A title and a symbol are how it looks. They are not something it sets.
        Press(window, "Symbol: Game");
        editor.Title = "Game";
        Rig.Settle();
        Assert.False(editor.CanSave);
        Assert.False(window.Called("Save").IsEnabled);
        editor.Save.Execute(null);
        Rig.Settle();
        Assert.Empty(rig.Store.Current.Modes);
        Assert.NotNull(rig.Shell.ModeEditor); // still open
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Delete"); // nothing to delete yet
    }

    [AvaloniaFact]
    public void What_is_picked_and_saved_is_in_the_file_the_panel_the_tray_menu_and_after_a_restart()
    {
        using var rig = new Rig(modes: false);
        var menu = new TrayMenu(rig.Shell, () => { });
        // The way to Settings is through the panel, so the panel has been open before there is a mode.
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        Assert.Empty(ModeTiles(panel));
        Press(panel, "Settings");
        Assert.False(rig.Shell.View.IsPanelOpen);
        Press(rig.Shell.Settings!, "Add a mode");
        var window = rig.Shell.ModeEditor!;
        var editor = Editor(rig.Shell);

        Press(window, "Symbol: Game");
        var title = window.Named<TextBox>("TitleBox");
        title.Focus();
        window.KeyTextInput("Game");
        Rig.Settle();
        Assert.Equal("Game", editor.Title); // what is typed reaches the mode
        Press(window, "Input: Optical");
        Press(window, "Output: Speakers");
        Assert.Equal("This mode switches to optical input and speakers.", editor.Summary);
        Assert.True(window.Called("Save").IsEnabled);
        Press(window, "Save");

        Assert.Null(rig.Shell.ModeEditor); // saved: the window has gone
        var expected = new Mode { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Speakers };
        Assert.Equal([expected], rig.Store.Current.Modes);
        Assert.Contains("\"name\": \"Game\"", File.ReadAllText(rig.Store.FilePath));

        // Settings lists it, with what it sets.
        var row = Assert.Single(Assert.IsType<SettingsViewModel>(rig.Shell.Settings!.DataContext).Modes);
        Assert.Equal(("Game", "Optical · Speakers"), (row.Title, row.Summary));

        // The tray menu has it, and so has the panel. Used there, it sets the amp and lights up.
        Assert.True(TrayMenuTests.Item(menu, "Modes").IsVisible);
        Assert.Equal(["Game"], TrayMenuTests.Item(menu, "Modes").Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header));
        rig.Shell.View.TrayClicked();
        Assert.Same(panel, rig.Shell.Panel); // the same panel as before: the row has come to it
        Assert.Equal(["Game"], ModeTiles(panel));
        var tile = panel.Called("Game");
        Assert.False(Assert.IsType<StateButton>(tile).IsOn);
        panel.Click(tile);
        Assert.Equal((Input.Optical, Output.Speakers), (rig.Amp.State.Input, rig.Amp.State.Output));
        Assert.True(((StateButton)tile).IsOn);
        Assert.True(TrayMenuTests.Item(menu, "Game").IsChecked);

        Assert.Equal([expected], rig.Restarted().Modes);
    }

    [AvaloniaFact]
    public void The_first_mode_brings_the_row_to_a_widget_that_is_open_and_the_last_one_takes_it_away()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.Start();
        rig.Shell.View.IsExpanded = true;
        var widget = Assert.IsType<Views.WidgetWindow>(rig.Shell.Widget);
        Rig.Settle();
        Assert.Empty(ModeTiles(widget));
        var without = widget.ClientSize.Height;

        rig.Shell.EditMode();
        Press(rig.Shell.ModeEditor!, "Symbol: Music");
        Press(rig.Shell.ModeEditor!, "Output: Speakers");
        Press(rig.Shell.ModeEditor!, "Save");
        Assert.Equal(["Music"], ModeTiles(widget));
        Assert.True(widget.ClientSize.Height > without + 30, $"the card is {widget.ClientSize.Height} high with a row of modes and {without} without");

        widget.Click(widget.Called("Music"));
        Assert.Equal(Output.Speakers, rig.Amp.State.Output);

        rig.Shell.RemoveMode(0);
        Rig.Settle();
        Assert.Empty(ModeTiles(widget));
        Assert.Equal(without, widget.ClientSize.Height);
    }

    [AvaloniaFact]
    public void The_amps_own_settings_can_be_taken_over_and_the_level_is_left_out()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        // The simulated amp: headphones on USB, loudness on, crossfeed off, the LED on, the first EQ profile.
        Press(window, "Use what the amp is set to");
        Assert.Equal(new Mode { Output = Output.Headphones, Input = Input.Usb, ProfileId = "1", Loudness = Switch.On, Crossfeed = Switch.Off, Led = Switch.On }, editor.Mode);
        Assert.Null(editor.Mode.VolumeDb);
        Assert.Equal("Flat", editor.ProfileCaption);

        // What was set on the amp itself since the app last looked is taken over too: the amp is asked first.
        Press(window, "Loudness: Leave");
        rig.Amp.SetLoudness(false);
        Press(window, "Use what the amp is set to");
        Assert.Equal(Switch.Off, editor.Mode.Loudness);

        // An amp that cannot be reached has nothing to take over.
        rig.Amp.Pretend(Link.NotFound);
        Rig.Settle();
        Press(window, "Output: Leave");
        Assert.False(window.Called("Use what the amp is set to").IsEnabled);
        editor.UseAmp.Execute(null);
        Assert.Null(editor.Mode.Output);
    }

    [AvaloniaFact]
    public void A_level_starts_where_the_amp_is_and_stops_at_the_ceiling_of_the_modes_output()
    {
        using var rig = new Rig(new Settings { Limits = new Limits { HeadphonesCeilingDb = -20, SpeakersCeilingDb = -6 } }, modes: false);
        rig.Shell.EditMode();
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Assert.False(editor.HasVolume);
        Press(window, "Volume: set a level");
        Assert.Equal(-32, editor.Mode.VolumeDb); // the headphones are live, at −32
        Assert.Equal("−32.0 dB", editor.VolumeText);

        for (var i = 0; i < 20; i++) editor.VolumeUp.Execute(null);
        Assert.Equal(-20, editor.Mode.VolumeDb); // their ceiling
        Assert.Equal("−20.0 dB", editor.VolumeText); // and what is shown stops there too
        Press(window, "Volume: lower");
        Assert.Equal(-21, editor.Mode.VolumeDb);

        // The level is for the output the mode switches to.
        Press(window, "Output: Speakers");
        for (var i = 0; i < 40; i++) editor.VolumeUp.Execute(null);
        Assert.Equal(-6, editor.Mode.VolumeDb);
        Press(window, "Output: Headphones");
        Assert.Equal(-20, editor.Mode.VolumeDb); // and comes down with it
        Assert.Equal("−20.0 dB", editor.VolumeText);
        Press(window, "Output: Speakers");
        Assert.Equal(-6, editor.Mode.VolumeDb); // what was set for the speakers is still what it was

        // A press of + at the ceiling does nothing, also not later, when the mode's output has more room.
        Press(window, "Output: Headphones");
        Press(window, "Volume: raise");
        Assert.Equal(-20, editor.Mode.VolumeDb);
        rig.Shell.SetLimits(new Limits { HeadphonesCeilingDb = -20, SpeakersCeilingDb = 0 });
        Press(window, "Output: Speakers");
        Assert.Equal(-20, editor.Mode.VolumeDb);
        Press(window, "Output: Headphones");

        for (var i = 0; i < 100; i++) editor.VolumeDown.Execute(null);
        Assert.Equal(Volume.FloorDb, editor.Mode.VolumeDb);
        Press(window, "Volume: Leave");
        Assert.Null(editor.Mode.VolumeDb);
    }

    [AvaloniaFact]
    public void A_ceiling_lowered_while_the_editor_is_open_takes_the_level_shown_and_saved_down_with_it()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Press(window, "Output: Speakers");
        Press(window, "Volume: set a level");
        for (var i = 0; i < 60; i++) editor.VolumeUp.Execute(null);
        Assert.Equal(0, editor.Mode.VolumeDb); // the ceiling the app comes with

        rig.Shell.SetLimits(new Limits { SpeakersCeilingDb = -12 });
        Rig.Settle();
        // On the screen, not only in what would be saved.
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == Volume.Format(-12) + " dB");
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == Volume.Format(0) + " dB");
        Press(window, "Save");
        Assert.Equal(-12, Assert.Single(rig.Store.Current.Modes).VolumeDb);
    }

    [AvaloniaFact]
    public void The_eq_profiles_to_pick_from_are_those_of_the_modes_output()
    {
        using var rig = new StubRig();
        rig.Amp.Is(new AmpState
        {
            Link = Link.Connected, Output = Output.Speakers, ActiveProfile = "2",
            Profiles = [new("0", "Flat", Output.Headphones), new("1", "Bass", Output.Headphones), new("2", "Room", Output.Speakers)],
        });
        rig.Shell.EditMode();
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Assert.Equal(["Room"], editor.Profiles.Select(choice => choice.Caption)); // the speakers are live
        Assert.Equal("Pick a profile", editor.ProfileCaption);

        Press(window, "Output: Headphones");
        Assert.Equal(["Flat", "Bass"], editor.Profiles.Select(choice => choice.Caption));
        editor.Profiles[1].Pick.Execute(null);
        Assert.Equal(("1", "Bass"), (editor.Mode.ProfileId, editor.ProfileCaption));
        Assert.True(editor.HasProfile && editor.Profiles[1].IsOn);

        // A profile belongs to one output: on the other it is no longer a choice.
        Press(window, "Output: Speakers");
        Assert.Null(editor.Mode.ProfileId);
        editor.Profiles[0].Pick.Execute(null);
        Press(window, "EQ profile: Leave");
        Assert.Null(editor.Mode.ProfileId);
    }

    [AvaloniaFact]
    public void A_profile_is_picked_by_a_click_in_the_list_which_then_closes()
    {
        using var rig = new StubRig();
        rig.Amp.Is(new AmpState { Link = Link.Connected, Output = Output.Headphones, Profiles = [new("0", "Flat", Output.Headphones), new("1", "Bass", Output.Headphones)] });
        rig.Shell.EditMode();
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        var picker = window.Named<StateButton>("ProfilePicker");

        Press(window, "EQ profile: pick one");
        Assert.True(picker.Flyout!.IsOpen);
        Press(window, "EQ profile: Bass"); // with the pointer, as a person does it
        Assert.Equal(("1", "Bass"), (editor.Mode.ProfileId, editor.ProfileCaption));
        Assert.False(picker.Flyout.IsOpen);

        // And the other one, the same way: the list is as good the second time.
        Press(window, "EQ profile: pick one");
        Press(window, "EQ profile: Flat");
        Assert.Equal("0", editor.Mode.ProfileId);
        Assert.False(picker.Flyout.IsOpen);
    }

    [AvaloniaFact]
    public void Without_the_amp_there_are_no_profiles_to_pick_and_one_a_mode_has_is_kept()
    {
        var mode = new Mode { Name = "Desk", Output = Output.Speakers, ProfileId = "2" };
        using var rig = new StubRig(mode);
        rig.Amp.Is(new AmpState { Link = Link.NotFound });
        rig.Shell.EditMode(0);
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Assert.False(editor.CanPickProfile);
        Assert.False(window.Called("EQ profile: pick one").IsEnabled);
        Assert.Equal("Profile 2", editor.ProfileCaption);
        // Which output a profile is for is the amp's to say. While it is away, changing the output drops nothing.
        Press(window, "Output: Headphones");
        Assert.Equal("2", editor.Mode.ProfileId);
        Press(window, "Output: Speakers");
        Press(window, "Loudness: On");
        Press(window, "Save");
        Assert.Equal(mode with { Loudness = Switch.On }, Assert.Single(rig.Shell.Modes));

        // A new mode, still without the amp: the picker says why it is empty.
        rig.Shell.EditMode();
        Assert.Equal("Amp not connected", Editor(rig.Shell).ProfileCaption);
        // The amp comes back while the editor is open.
        rig.Amp.Is(new AmpState { Link = Link.Connected, Output = Output.Speakers, Profiles = [new("2", "Room", Output.Speakers)] });
        Rig.Settle();
        Assert.True(Editor(rig.Shell).CanPickProfile);
        Assert.Equal("Pick a profile", Editor(rig.Shell).ProfileCaption);
    }

    // ---- Changing, ordering and removing

    [AvaloniaFact]
    public void A_mode_that_is_changed_keeps_its_place_and_one_that_is_deleted_is_gone()
    {
        using var rig = new Rig();
        rig.Shell.EditMode(1);
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Assert.Equal("Edit mode", window.Title);
        Assert.Equal(Samples.Modes[1], editor.Mode); // it opens as the mode is
        Assert.Equal("Music", editor.Title);
        Assert.True(editor.Symbols.Single(choice => choice.Caption == "Music").IsOn);

        editor.Title = "Tunes";
        Press(window, "Loudness: On");
        Press(window, "Save");
        var changed = Samples.Modes[1] with { Name = "Tunes", Loudness = Switch.On };
        Assert.Equal([Samples.Modes[0], changed, Samples.Modes[2], Samples.Modes[3], Samples.Modes[4]], rig.Store.Current.Modes);
        Assert.Equal(["Game", "Tunes", "PC", "Movies", "Night"], rig.Shell.Amp.Modes.Select(item => item.Label));

        rig.Shell.EditMode(1);
        Press(rig.Shell.ModeEditor!, "Delete");
        Assert.Null(rig.Shell.ModeEditor);
        Assert.Equal(["Game", "PC", "Movies", "Night"], rig.Store.Current.Modes.Select(mode => mode.Name));
        Assert.Equal(["Game", "PC", "Movies", "Night"], rig.Shell.Amp.Modes.Select(item => item.Label));

        // Cancel changes nothing.
        rig.Shell.EditMode(0);
        Press(rig.Shell.ModeEditor!, "Output: Leave");
        Press(rig.Shell.ModeEditor!, "Cancel");
        Assert.Null(rig.Shell.ModeEditor);
        Assert.Equal(Samples.Modes[0], rig.Store.Current.Modes[0]);
    }

    [AvaloniaFact]
    public void Enter_in_the_title_saves_what_can_be_saved_and_Esc_leaves_things_as_they_were()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var window = rig.Shell.ModeEditor!;
        window.Named<TextBox>("TitleBox").Focus();
        window.KeyTextInput("Desk");
        Key(window, PhysicalKey.Enter);
        Assert.Same(window, rig.Shell.ModeEditor); // it sets nothing yet: the window stays, and no mode was made
        Assert.Empty(rig.Store.Current.Modes);

        Press(window, "Output: Speakers");
        window.Named<TextBox>("TitleBox").Focus();
        Key(window, PhysicalKey.Enter);
        Assert.Null(rig.Shell.ModeEditor);
        Assert.Equal([new Mode { Name = "Desk", Output = Output.Speakers }], rig.Store.Current.Modes);

        rig.Shell.EditMode(0);
        window = rig.Shell.ModeEditor!;
        Press(window, "Output: Headphones");
        Key(window, PhysicalKey.Escape);
        Assert.Null(rig.Shell.ModeEditor);
        Assert.Equal(Output.Speakers, Assert.Single(rig.Store.Current.Modes).Output);

        static void Key(Window window, PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            Rig.Settle();
            if (window.IsVisible) window.KeyReleaseQwerty(key, RawInputModifiers.None); // a window the key closed is not there for the key to come up in
            Rig.Settle();
        }
    }

    [AvaloniaFact]
    public void Opening_another_mode_replaces_the_editor_and_what_was_not_saved_is_dropped()
    {
        using var rig = new Rig();
        rig.Shell.EditMode(0);
        var first = rig.Shell.ModeEditor!;
        Press(first, "Output: Headphones"); // picked, not saved

        rig.Shell.EditMode(1);
        Rig.Settle();
        Assert.NotSame(first, rig.Shell.ModeEditor); // one mode at a time
        Assert.False(first.IsVisible);
        Assert.Equal("Music", Editor(rig.Shell).Title);
        Assert.Equal(Samples.Modes, rig.Store.Current.Modes);

        // The one that is open now still saves to its own place.
        Press(rig.Shell.ModeEditor!, "LED: Off");
        Press(rig.Shell.ModeEditor!, "Save");
        Assert.Equal(Samples.Modes[1] with { Led = Switch.Off }, rig.Store.Current.Modes[1]);
        Assert.Equal(Samples.Modes[0], rig.Store.Current.Modes[0]);
    }

    [AvaloniaFact]
    public void The_arrows_in_settings_set_the_order_of_the_row_everywhere()
    {
        using var rig = new Rig();
        var menu = new TrayMenu(rig.Shell, () => { });
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = rig.Shell.Settings!;
        var list = Assert.IsType<SettingsViewModel>(settings.DataContext);
        Assert.Equal(["Game", "Music", "PC", "Movies", "Night"], list.Modes.Select(row => row.Title));
        Assert.False(settings.Called("Move Game up").IsEnabled); // the first cannot go further up
        Assert.False(settings.Called("Move Night down").IsEnabled);

        Press(settings, "Move Music up");
        Press(settings, "Move Movies down");
        string[] order = ["Music", "Game", "PC", "Night", "Movies"];
        Assert.Equal(order, rig.Store.Current.Modes.Select(mode => mode.Name));
        Assert.Equal(order, list.Modes.Select(row => row.Title));
        Assert.Equal(order, rig.Shell.Amp.Modes.Select(item => item.Label));
        Assert.Equal(order, TrayMenuTests.Item(menu, "Modes").Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header));
        Assert.False(settings.Called("Move Music up").IsEnabled);

        // Edit opens the editor on that line's mode.
        Press(settings, "Edit Night");
        Assert.Equal("Night", Editor(rig.Shell).Title);
    }

    [AvaloniaFact]
    public void A_right_click_on_a_mode_offers_to_edit_it_and_to_remove_it()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;

        var offered = RightClick(panel, "PC");
        Assert.Equal(["Edit…", "Remove"], offered.Select(item => item.Header));
        Shots.Save(panel, "panel-mode-menu");
        Assert.True(rig.Shell.View.IsPanelOpen); // the menu belongs to the panel: opening it does not send the panel away
        Assert.Equal(Output.Headphones, rig.Amp.State.Output); // and a right-click does not use the mode
        Choose(offered[0]);
        Assert.Equal("PC", Editor(rig.Shell).Title);
        Assert.False(rig.Shell.View.IsPanelOpen); // the editor is what was asked for
        Press(rig.Shell.ModeEditor!, "Cancel");

        rig.Shell.View.TrayClicked();
        Choose(RightClick(panel, "PC")[1]);
        Assert.Equal(["Game", "Music", "Movies", "Night"], rig.Store.Current.Modes.Select(mode => mode.Name));
        Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "PC");

        // The widget shows the same row, with the same menu.
        rig.Shell.Start();
        rig.Shell.View.IsExpanded = true;
        var widget = Assert.IsType<Views.WidgetWindow>(rig.Shell.Widget);
        Rig.Settle();
        Assert.Equal(["Game", "Music", "Movies", "Night"], widget.GetVisualDescendants().OfType<StateButton>().Where(button => button.DataContext is ModeItem && button.IsEffectivelyVisible).Select(button => ((ModeItem)button.DataContext!).Label));
        Choose(RightClick(widget, "Night")[1]);
        Assert.Equal(["Game", "Music", "Movies"], rig.Store.Current.Modes.Select(mode => mode.Name));

        static List<MenuItem> RightClick(Window window, string mode)
        {
            var tile = window.Called(mode);
            var at = window.PointOn(tile);
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Rig.Settle();
            var menu = Assert.IsType<MenuFlyout>(tile.ContextFlyout);
            Assert.True(menu.IsOpen);
            return [.. menu.Items.OfType<MenuItem>()];
        }

        static void Choose(MenuItem item)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Rig.Settle();
        }
    }

    [AvaloniaFact]
    public void A_mode_without_a_title_shows_its_symbol_alone_and_larger()
    {
        using var rig = new Rig(new Settings
        {
            Modes = [new() { Name = "Game", Symbol = ModeSymbol.Game, Input = Input.Optical }, new() { Symbol = ModeSymbol.Music, Output = Output.Headphones }, new() { Symbol = ModeSymbol.Tiles, Led = Switch.Off }],
        });
        var menu = new TrayMenu(rig.Shell, () => { });
        Assert.Equal(["Game", "Music", "Mode 3"], TrayMenuTests.Item(menu, "Modes").Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header));

        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        var titled = panel.Called("Game").GetVisualDescendants().OfType<StrokeIcon>().Single(icon => icon.IsEffectivelyVisible);
        var untitled = panel.Called("Music").GetVisualDescendants().OfType<StrokeIcon>().Single(icon => icon.IsEffectivelyVisible);
        Assert.Equal((20, 28), (titled.Size, untitled.Size));
        Assert.DoesNotContain(panel.Called("Music").GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible);
        Shots.Save(panel, "panel-own-modes");

        rig.Shell.View.OpenSettings.Execute(null);
        var rows = Assert.IsType<SettingsViewModel>(rig.Shell.Settings!.DataContext).Modes;
        Assert.Equal(["Game", "No title", "No title"], rows.Select(row => row.Title));
        Assert.Equal(["Edit Game", "Edit Music", "Edit Mode 3"], rows.Select(row => row.EditName));
        Shots.Save(rig.Shell.Settings!, "settings-modes");
    }

    [AvaloniaFact]
    public void Ten_modes_is_the_most()
    {
        var ten = Enumerable.Range(1, Shell.MaxModes).Select(i => new Mode { Name = "M" + i, Led = Switch.On }).ToList();
        using var rig = new Rig(new Settings { Modes = ten });
        rig.Shell.View.OpenSettings.Execute(null);
        var settings = rig.Shell.Settings!;
        var list = Assert.IsType<SettingsViewModel>(settings.DataContext);
        Assert.True(list.IsFull);
        Assert.DoesNotContain(settings.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == "Add a mode");
        Assert.Contains(settings.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == "10 modes is the most.");
        rig.Shell.EditMode();
        Assert.Null(rig.Shell.ModeEditor);
        rig.Shell.SaveMode(null, new Mode { Name = "One more", Led = Switch.Off });
        Assert.Equal(Shell.MaxModes, rig.Store.Current.Modes.Count);

        // With one gone there is room again.
        rig.Shell.RemoveMode(0);
        Rig.Settle();
        Assert.False(list.IsFull);
        Assert.True(settings.Called("Add a mode").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void A_mode_whose_line_was_removed_while_it_was_being_changed_is_saved_as_a_new_one()
    {
        using var rig = new Rig();
        rig.Shell.EditMode(3); // Movies
        var editor = Editor(rig.Shell);
        rig.Shell.RemoveMode(0); // the row moves under the editor
        editor.Title = "Films";
        editor.Save.Execute(null);
        Assert.Equal(["Music", "PC", "Films", "Night"], rig.Store.Current.Modes.Select(mode => mode.Name)); // still in the place of the one it was

        rig.Shell.EditMode(2);
        editor = Editor(rig.Shell);
        rig.Shell.RemoveMode(2); // the very one
        editor.Save.Execute(null);
        Assert.Equal(["Music", "PC", "Night", "Films"], rig.Store.Current.Modes.Select(mode => mode.Name));
    }

    [AvaloniaFact]
    public void A_title_is_no_longer_than_fits_under_a_symbol()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.EditMode();
        var editor = Editor(rig.Shell);
        editor.Title = "The loudest of all my modes";
        Assert.Equal(ModeEditorViewModel.TitleLength, editor.Title.Length);
        Assert.Equal(ModeEditorViewModel.TitleLength, rig.Shell.ModeEditor!.Named<TextBox>("TitleBox").MaxLength);
        editor.Title = "  Desk  ";
        Assert.Equal("Desk", editor.Mode.Name);
    }

    // ---- The screens, for a person to look at

    [AvaloniaFact]
    public void The_modes_section_and_the_editor_as_drawn()
    {
        using var rig = new Rig(modes: false);
        rig.Shell.View.OpenSettings.Execute(null);
        Shots.Save(rig.Shell.Settings!, "settings-no-modes");

        rig.Shell.EditMode();
        Shots.Save(rig.Shell.ModeEditor!, "mode-editor-new");
        var (window, editor) = (rig.Shell.ModeEditor!, Editor(rig.Shell));
        Press(window, "Symbol: Game");
        window.Named<TextBox>("TitleBox").Focus();
        window.KeyTextInput("Game");
        Shots.Save(window, "mode-editor-typing"); // the field that is typed into shows that it is
        Press(window, "Input: Optical");
        Press(window, "Output: Speakers");
        Shots.Save(window, "mode-editor-game");
        Press(window, "Save");

        rig.Shell.SaveMode(null, new Mode { Name = "Night", Symbol = ModeSymbol.Night, Output = Output.Headphones, ProfileId = "2", VolumeDb = -45, Loudness = Switch.On, Led = Switch.Off });
        rig.Shell.EditMode(1);
        Shots.Save(rig.Shell.ModeEditor!, "mode-editor-night");
    }

    /// <summary>The app around an amp that is whatever the test says it is.</summary>
    private sealed class StubRig : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "element-iv-tests", Guid.NewGuid().ToString("N"));

        public StubRig(params Mode[] modes)
        {
            var store = new SettingsStore(Path.Combine(_folder, "settings.json"));
            store.Update(settings => settings with { Modes = modes });
            Shell = new Shell(Amp, store, new FakeStartup(), new Clock());
        }

        public StubAmp Amp { get; } = new();

        public Shell Shell { get; }

        public void Dispose()
        {
            Shell.Quit();
            Rig.Settle();
            try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

/// <summary>An amp that is whatever a test says it is, for what only reads it.</summary>
internal sealed class StubAmp : IAmp
{
    public AmpState State { get; private set; } = new() { Link = Link.Connected };

    public Limits Limits { get; set; } = new();

    public event Action<AmpState>? Changed;

    public event Action<Notice>? Noticed { add { } remove { } }

    public void Is(AmpState state)
    {
        State = state;
        Changed?.Invoke(state);
        Rig.Settle();
    }

    public void Start() { }

    public Task Nudge(double deltaDb) => Task.CompletedTask;

    public Task MoveTo(double targetDb) => Task.CompletedTask;

    public Task Hold() => Task.CompletedTask;

    public Task SetMuted(bool muted) => Task.CompletedTask;

    public Task Select(Output output) => Task.CompletedTask;

    public Task Select(Input input) => Task.CompletedTask;

    public Task SetLoudness(bool on) => Task.CompletedTask;

    public Task SetCrossfeed(bool on) => Task.CompletedTask;

    public Task SetLed(bool on) => Task.CompletedTask;

    public Task Select(DacFilter filter) => Task.CompletedTask;

    public Task ActivateProfile(string id) => Task.CompletedTask;

    public Task Run(Mode mode) => Task.CompletedTask;

    public Task Refresh() => Task.CompletedTask;

    /// <summary>Every call of <see cref="Follow"/>, the last one last.</summary>
    public List<TimeSpan?> Follows { get; } = [];

    public void Follow(TimeSpan? every) => Follows.Add(every);

    public Task<AmpState> Read() => Task.FromResult(State);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
