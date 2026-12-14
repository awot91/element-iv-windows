using Avalonia.Controls;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using Avalonia.Headless.XUnit;
using ElementIV.App.ViewModels;
using ElementIV.App.Views;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// Every view is opened and drawn in every state it has. A view that names a resource that is not
/// there, or binds to something that is not there, fails here and not on somebody's desktop. The
/// pictures land in artifacts/screens.
/// </summary>
public class ScreenTests
{
    [AvaloniaFact]
    public void The_panel_in_its_states()
    {
        using var rig = new Rig();
        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        Shots.Save(panel, "panel");

        rig.Amp.SetMuted(true);
        Shots.Save(panel, "panel-muted");
        rig.Amp.SetMuted(false);

        rig.Amp.MoveTo(0);
        Shots.Save(panel, "panel-ceiling");

        rig.Amp.Select(Output.Speakers);
        rig.Amp.Select(Output.Headphones); // lowered to −40 first, and says so
        Shots.Save(panel, "panel-notice");

        rig.Amp.Pretend(Link.NotFound);
        Shots.Save(panel, "panel-not-found");
        rig.Amp.Pretend(Link.Busy);
        Shots.Save(panel, "panel-busy");
    }

    [AvaloniaFact]
    public void The_widget_in_its_states()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var widget = rig.Shell.Widget!;
        Shots.Save(widget, "pill");
        rig.Amp.SetMuted(true);
        Shots.Save(widget, "pill-muted");
        rig.Amp.SetMuted(false);
        rig.Amp.Pretend(Link.NotFound);
        Shots.Save(widget, "pill-not-found");
        rig.Amp.Pretend(Link.Connected);

        rig.Shell.View.ToggleExpanded.Execute(null);
        Shots.Save(widget, "card");
        rig.Amp.SetMuted(true);
        Shots.Save(widget, "card-muted");
        rig.Amp.SetMuted(false);
        rig.Amp.MoveTo(0);
        Shots.Save(widget, "card-ceiling");
        rig.Amp.MoveTo(-32);
        rig.Amp.Pretend(Link.Busy);
        Shots.Save(widget, "card-busy");
        rig.Amp.Pretend(Link.Connected);

        rig.Shell.View.ToggleExpanded.Execute(null);
        rig.Amp.Select(Output.Speakers);
        Shots.Save(widget, "pill-speakers");
        rig.Amp.Select(Output.Headphones); // lowered to −40 first; with only the pill showing, a note beside it says so
        Shots.Save(rig.Shell.Note!, "note-beside-pill");
    }

    [AvaloniaFact]
    public void The_settings_window_and_the_note()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        rig.Shell.View.OpenSettings.Execute(null);
        Shots.Save(rig.Shell.Settings!, "settings");
        rig.Shell.View.HideWidget.Execute(null);
        Shots.Save(rig.Shell.Note!, "note-still-running");
    }

    [AvaloniaFact]
    public void Without_modes_there_is_no_place_for_them()
    {
        using var rig = new Rig(new Settings { Expanded = true }, modes: false);
        rig.Shell.Start();
        Assert.False(rig.Shell.Amp.HasModes);
        var widget = rig.Shell.Widget!;
        Assert.DoesNotContain(widget.GetVisualDescendants().OfType<StateButton>(), button => button.DataContext is ModeItem && button.IsEffectivelyVisible);
        Shots.Save(widget, "card-no-modes");

        rig.Shell.View.TrayClicked();
        var panel = rig.Shell.Panel!;
        Rig.Settle();
        Assert.DoesNotContain(panel.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Modes" && text.IsEffectivelyVisible);
        Shots.Save(panel, "panel-no-modes");

        var menu = new TrayMenu(rig.Shell, quit: () => { });
        Assert.False(TrayMenuTests.Item(menu, "Modes").IsVisible);
    }

    [AvaloniaFact]
    public void The_tray_menu()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var menu = new TrayMenu(rig.Shell, quit: () => { });
        // Avalonia draws the tray's menu on Windows with these same controls; this is that menu without the tray.
        var window = new Window
        {
            SizeToContent = SizeToContent.WidthAndHeight, WindowDecorations = WindowDecorations.None, Background = null,
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Content = new MenuFlyoutPresenter { ItemsSource = menu.Menu.Items.Select(Managed).ToList() },
        };
        window.Show();
        Shots.Save(window, "tray-menu");
        window.Close();

        static object Managed(NativeMenuItemBase item) => item is NativeMenuItem native and not NativeMenuItemSeparator
            ? new MenuItem
            {
                Header = native.Header, ToggleType = native.ToggleType, IsChecked = native.IsChecked, IsEnabled = native.IsEnabled,
                IsVisible = native.IsVisible, ItemsSource = native.Menu?.Items.Select(Managed).ToList(),
            }
            : new Separator();
    }
}
