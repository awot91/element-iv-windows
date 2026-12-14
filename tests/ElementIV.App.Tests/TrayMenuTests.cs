using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace ElementIV.App.Tests;

/// <summary>The right-click menu of the tray icon.</summary>
public class TrayMenuTests
{
    internal static NativeMenuItem Item(TrayMenu menu, string header) =>
        All(menu.Menu).First(item => item.Header == header);

    internal static void Click(NativeMenuItem item)
    {
        ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();
        Rig.Settle();
    }

    private static IEnumerable<NativeMenuItem> All(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).SelectMany(item => item.Menu is null ? [item] : All(item.Menu).Prepend(item));

    [AvaloniaFact]
    public void It_has_what_was_agreed_in_that_order()
    {
        using var rig = new Rig();
        var menu = new TrayMenu(rig.Shell, () => { });
        var headers = menu.Menu.Items.Select(item => item is NativeMenuItemSeparator ? "—" : ((NativeMenuItem)item).Header);
        Assert.Equal(["Floating widget", "Open panel", "—", "Mute", "Modes", "—", "Start with Windows", "Settings", "—", "Quit"], headers);
        Assert.Equal(["Game", "Music", "PC", "Movies", "Night"], Item(menu, "Modes").Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header));
    }

    [AvaloniaFact]
    public void Its_ticks_follow_what_is_so()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var menu = new TrayMenu(rig.Shell, () => { });
        Assert.True(Item(menu, "Floating widget").IsChecked);
        Assert.False(Item(menu, "Mute").IsChecked);

        rig.Shell.View.HideWidget.Execute(null);
        rig.Amp.SetMuted(true);
        rig.Amp.Select(Output.Speakers); // USB and speakers: the mode called PC
        rig.Amp.SetMuted(true);
        Assert.False(Item(menu, "Floating widget").IsChecked);
        Assert.True(Item(menu, "Mute").IsChecked);
        Assert.True(Item(menu, "PC").IsChecked);
        Assert.False(Item(menu, "Game").IsChecked);

        rig.Amp.Pretend(Link.NotFound);
        Assert.False(Item(menu, "Mute").IsEnabled);
        Assert.False(Item(menu, "Modes").IsEnabled);
    }

    [AvaloniaFact]
    public void Its_items_do_what_they_say()
    {
        using var rig = new Rig();
        rig.Shell.Start();
        var quits = 0;
        var menu = new TrayMenu(rig.Shell, () => quits++);

        Click(Item(menu, "Floating widget"));
        Assert.False(rig.Shell.Widget!.IsVisible);
        Click(Item(menu, "Floating widget"));
        Assert.True(rig.Shell.Widget.IsVisible);

        Click(Item(menu, "Open panel"));
        Assert.True(rig.Shell.Panel!.IsVisible);

        Click(Item(menu, "Mute"));
        Assert.True(rig.Amp.State.Muted);

        Click(Item(menu, "Game"));
        Assert.Equal((Input.Optical, Output.Speakers), (rig.Amp.State.Input, rig.Amp.State.Output));

        Click(Item(menu, "Settings"));
        Assert.NotNull(rig.Shell.Settings);

        Assert.Equal(0, quits);
        Click(Item(menu, "Quit"));
        Assert.Equal(1, quits);
    }

    [AvaloniaFact]
    public void Hovering_over_the_icon_says_the_level_or_why_there_is_none()
    {
        using var rig = new Rig();
        Assert.Equal("Element IV: −32.0 dB, headphones", TrayMenu.ToolTip(rig.Shell.Amp));
        rig.Amp.SetMuted(true);
        Assert.Equal("Element IV: −32.0 dB, headphones, muted", TrayMenu.ToolTip(rig.Shell.Amp));
        rig.Amp.Pretend(Link.NotFound);
        Assert.Equal("Element IV: not found", TrayMenu.ToolTip(rig.Shell.Amp));
    }
}
