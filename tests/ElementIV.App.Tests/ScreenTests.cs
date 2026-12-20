using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using ElementIV.App.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using ElementIV.App.ViewModels;
using ElementIV.App.Views;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>
/// Every view is opened and drawn in every state it has. A view that names a resource that is not
/// there, or binds to something that is not there, fails here and not on somebody's desktop. The
/// pictures land in artifacts/screens, set up the way the design shows them, to be laid beside it.
/// </summary>
public class ScreenTests
{
    /// <summary>The EQ profiles of the design.</summary>
    private static readonly EqProfile[] Profiles = [new("1", "DCA E3 Harman"), new("2", "Flat"), new("3", "Desk speakers"), new("4", "IEM")];

    /// <summary>An amp in memory, set the way the design shows it: headphones at −28 by way of Music, speakers at −18.5.</summary>
    private static Rig AsDesigned(Settings? settings = null, TimeSpan? risePause = null, TimeSpan? idleClose = null)
    {
        var rig = new Rig(settings, simulated: false, amp: clock => new DemoAmp
        {
            Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = idleClose ?? TimeSpan.Zero, Clock = clock, EqProfiles = Profiles,
        });
        rig.Amp.Select(Output.Speakers);
        rig.Amp.MoveTo(-18.5);
        rig.Amp.Run(Samples.Modes[1]); // Music: headphones, USB, loudness off
        rig.Amp.MoveTo(-28);
        rig.Amp.SetLoudness(false);
        Rig.Settle();
        rig.Shell.Amp.EndNote();
        return rig;
    }

    [AvaloniaFact]
    public void The_widget_closed_in_its_states()
    {
        using (var rig = AsDesigned(new Settings { WidgetShown = true }, idleClose: TimeSpan.FromMilliseconds(1)))
        {
            rig.Shell.Start();
            WaitForPort(rig);
            var widget = rig.Shell.Widget!;
            Shots.Save(widget, "pill");
            rig.Amp.SetMuted(true);
            Shots.Save(widget, "pill-muted");
            rig.Amp.SetMuted(false);
            rig.Amp.Select(Output.Speakers);
            Shots.Save(widget, "pill-speakers");
            rig.Amp.MoveTo(-20);
            rig.Amp.Select(Output.Headphones); // lowered to −40 first; the pill says so in place of its bar
            Rig.Settle();
            Assert.True(rig.Shell.Amp.HasPillNote);
            Assert.Null(rig.Shell.Note); // and no note of its own beside it
            Shots.Save(widget, "pill-turned-down");
            rig.Shell.Amp.EndNote();
            rig.Clock.Pass(TimeSpan.FromMinutes(2));
            rig.Amp.Pretend(Link.Busy);
            Shots.Save(widget, "pill-busy");
            rig.Amp.Pretend(Link.NotFound);
            Shots.Save(widget, "pill-not-found");
        }

        using (var rig = SlowRig(expanded: false))
        {
            rig.Amp.MoveTo(-12);
            Rig.Settle();
            Assert.True(rig.Shell.Amp.IsRising);
            Shots.Save(rig.Shell.Widget!, "pill-rising");
        }
    }

    [AvaloniaFact]
    public void The_widget_open_in_its_states()
    {
        using (var rig = AsDesigned(new Settings { WidgetShown = true, Expanded = true }, idleClose: TimeSpan.FromMilliseconds(1)))
        {
            rig.Shell.Start();
            WaitForPort(rig);
            var widget = rig.Shell.Widget!;
            Assert.Equal("Updated just now", rig.Shell.Amp.Status);
            Shots.Save(widget, "card");
            rig.Amp.SetMuted(true);
            Shots.Save(widget, "card-muted");
            rig.Amp.SetMuted(false);
            rig.Clock.Pass(TimeSpan.FromMinutes(2));
            rig.Amp.Pretend(Link.Busy);
            Rig.Settle();
            Assert.Equal("last updated 2 min ago", rig.Shell.Amp.Note);
            Shots.Save(widget, "card-busy");
            rig.Amp.Pretend(Link.Connected);
            WaitForPort(rig);

            rig.Amp.Select(Output.Speakers);
            rig.Amp.Select(Output.Headphones); // lowered to −40 first
            Rig.Settle();
            Shots.Save(widget, "card-turned-down");
            rig.Shell.Amp.EndNote();

            widget.Click(widget.Named<Button>("ProfileButton"));
            widget.MouseMove(new Point(1, 1)); // the pointer out of the way: nothing in the list is hovered
            Shots.SaveWithPopup(widget, "card-eq-list");
            widget.Named<Button>("ProfileButton").Flyout!.Hide();
            widget.Click(widget.Named<Button>("FilterButton"));
            widget.MouseMove(new Point(1, 1));
            Shots.SaveWithPopup(widget, "card-filter-list");
            widget.Named<Button>("FilterButton").Flyout!.Hide();
        }

        using (var rig = SlowRig(expanded: true))
        {
            rig.Amp.MoveTo(-22);
            Rig.Settle();
            Assert.Equal(("Connected", "rising to −22.0"), (rig.Shell.Amp.Status, rig.Shell.Amp.Note));
            Shots.Save(rig.Shell.Widget!, "card-rising");
        }

        using (var rig = AsDesigned(new Settings { WidgetShown = true, Expanded = true, Limits = new Limits { HeadphonesCeilingDb = -10 } }, idleClose: TimeSpan.FromMilliseconds(1)))
        {
            rig.Shell.Start();
            WaitForPort(rig);
            Shots.Save(rig.Shell.Widget!, "card-ceiling");
        }

        using (var rig = AsDesigned(new Settings { WidgetShown = true, Expanded = true, Modes = TenModes }, idleClose: TimeSpan.FromMilliseconds(1)))
        {
            rig.Shell.Start();
            WaitForPort(rig);
            Shots.Save(rig.Shell.Widget!, "card-ten-modes");
        }
    }

    [AvaloniaFact]
    public void The_panel_in_its_states()
    {
        using var rig = AsDesigned(idleClose: TimeSpan.FromMilliseconds(1));
        rig.Shell.View.TrayClicked();
        WaitForPort(rig);
        var panel = rig.Shell.Panel!;
        Assert.True(rig.Shell.View.IsWidgetShown); // "Float" is lit
        Shots.Save(panel, "panel");
        rig.Shell.View.Float.Execute(null); // the widget goes; the panel stays
        Assert.True(panel.IsVisible);
        Shots.Save(panel, "panel-widget-hidden");
        rig.Amp.Pretend(Link.NotFound);
        Shots.Save(panel, "panel-not-found");
    }

    [AvaloniaFact]
    public void The_settings_window_the_editor_and_the_note()
    {
        using var rig = AsDesigned(new Settings { WidgetShown = true });
        rig.Shell.Start();
        rig.Shell.View.OpenSettings.Execute(null);
        Shots.Save(rig.Shell.Settings!, "settings");
        rig.Shell.EditMode(1);
        Rig.Settle();
        Shots.Save(rig.Shell.ModeEditor!, "mode-editor");
        rig.Shell.ModeEditor!.Close();
        rig.Shell.View.HideWidget.Execute(null);
        Shots.Save(rig.Shell.Note!, "note-still-running");
    }

    [AvaloniaFact]
    public void A_simulated_amp_says_so()
    {
        using var rig = new Rig(new Settings { WidgetShown = true, Expanded = true });
        rig.Shell.Start();
        Assert.Equal("Simulated amp", rig.Shell.Amp.Status);
        Shots.Save(rig.Shell.Widget!, "card-simulated");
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
        Assert.DoesNotContain(panel.GetVisualDescendants().OfType<StateButton>(), button => button.DataContext is ModeItem && button.IsEffectivelyVisible);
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

    /// <summary>Ten modes, as in the design: two full rows.</summary>
    internal static IReadOnlyList<Mode> TenModes { get; } =
    [
        .. Samples.Modes,
        new() { Name = "Day", Symbol = ModeSymbol.Tiles, VolumeDb = -25 },
        new() { Name = "Calls", Symbol = ModeSymbol.Pc, Output = Output.Headphones, ProfileId = "2", Loudness = Switch.Off },
        new() { Name = "PS5", Symbol = ModeSymbol.Game, Input = Input.Optical, Output = Output.Headphones, Crossfeed = Switch.On },
        new() { Name = "IEM", Symbol = ModeSymbol.Music, Output = Output.Headphones, ProfileId = "4", VolumeDb = -60 },
        new() { Name = "Late", Symbol = ModeSymbol.Night, VolumeDb = -50 },
    ];

    /// <summary>As designed, with an amp in memory that takes an hour over each step up, so a rise can be seen on its way.</summary>
    private static Rig SlowRig(bool expanded)
    {
        var rig = new Rig(new Settings { WidgetShown = true, Expanded = expanded }, simulated: false, amp: clock => new DemoAmp
        {
            Latency = TimeSpan.Zero, RisePause = TimeSpan.Zero, IdleClose = TimeSpan.Zero, Clock = clock, EqProfiles = Profiles,
        });
        rig.Amp.Select(Output.Speakers);
        rig.Amp.MoveTo(-18.5);
        rig.Amp.Run(Samples.Modes[1]);
        rig.Amp.MoveTo(-28);
        Rig.Settle();
        rig.Shell.Amp.EndNote();
        rig.Shell.Start();
        rig.Amp.RisePause = TimeSpan.FromHours(1);
        return rig;
    }

    /// <summary>The amp in memory gives its port back a moment after the last command, on a thread of its own.</summary>
    private static void WaitForPort(Rig rig)
    {
        for (var waited = 0; rig.Amp.State.PortOpen && waited < 2000; waited += 5) Thread.Sleep(5);
        Rig.Settle();
    }
}
