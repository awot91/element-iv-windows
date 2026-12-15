using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using ElementIV.App.ViewModels;

namespace ElementIV.App;

/// <summary>
/// The icon in the tray, which is there for as long as the app runs. A left click opens the panel;
/// a right click opens the menu, the only place the app can be quit from.
/// </summary>
internal sealed class Tray : IDisposable
{
    /// <summary>
    /// Not the app's icon: that picture is dark, and at 16 px on a dark taskbar it all but disappears.
    /// This one has the amp on white.
    /// </summary>
    internal static readonly Uri IconUri = new("avares://ElementIV/Assets/tray.ico");

    private readonly Shell _shell;
    private readonly TrayIcon _icon;
    private readonly TrayMenu _menu;

    public Tray(Shell shell, Action quit)
    {
        _shell = shell;
        _menu = new TrayMenu(shell, quit);
        _icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(IconUri)),
            Menu = _menu.Menu,
            ToolTipText = TrayMenu.ToolTip(shell.Amp),
        };
        _icon.Clicked += (_, _) => shell.View.TrayClicked();
        shell.Amp.StateChanged += OnStateChanged;
    }

    public TrayIcon Icon => _icon;

    public void Dispose()
    {
        _shell.Amp.StateChanged -= OnStateChanged;
        _icon.Dispose();
    }

    private void OnStateChanged()
    {
        var text = TrayMenu.ToolTip(_shell.Amp);
        if (_icon.ToolTipText != text) _icon.ToolTipText = text;
    }
}

/// <summary>The right-click menu, kept apart from the icon so that it can be tested without a tray.</summary>
internal sealed class TrayMenu
{
    private readonly Shell _shell;
    private readonly NativeMenuItem _widget, _mute, _modes, _startup;
    private readonly List<(NativeMenuItem Item, ModeItem Mode)> _modeItems = [];

    public TrayMenu(Shell shell, Action quit)
    {
        _shell = shell;
        _widget = Item("Floating widget", () => shell.View.IsWidgetShown = !shell.View.IsWidgetShown, ticks: true);
        _mute = Item("Mute", () => shell.Amp.ToggleMute.Execute(null), ticks: true);
        _modes = new NativeMenuItem("Modes") { Menu = [] };
        ListModes();
        _startup = Item("Start with Windows", () => shell.StartsWithWindows = !shell.StartsWithWindows, ticks: true);
        Menu =
        [
            _widget,
            Item("Open panel", shell.View.OpenPanel),
            new NativeMenuItemSeparator(),
            _mute,
            _modes,
            new NativeMenuItemSeparator(),
            _startup,
            Item("Settings", () => shell.View.OpenSettings.Execute(null)),
            new NativeMenuItemSeparator(),
            Item("Quit", quit),
        ];
        shell.Amp.StateChanged += Refresh;
        shell.Amp.ModesChanged += () =>
        {
            ListModes();
            Refresh();
        };
        shell.View.PropertyChanged += (_, _) => Refresh();
        shell.StartupChanged += Refresh;
        Refresh();
    }

    public NativeMenu Menu { get; }

    /// <summary>What hovering over the icon says: the level and the output, or why there is none.</summary>
    public static string ToolTip(AmpViewModel amp) => amp.IsConnected
        ? $"Element IV: {amp.Level} dB, {amp.OutputName.ToLowerInvariant()}{(amp.IsMuted ? ", muted" : "")}"
        : $"Element IV: {amp.Status.ToLowerInvariant()}";

    /// <summary>The user's modes as they are now. They can be added, changed and removed while the app runs.</summary>
    private void ListModes()
    {
        _modeItems.Clear();
        _modes.Menu!.Items.Clear();
        foreach (var mode in _shell.Amp.Modes)
        {
            var item = Item(mode.Label, () => mode.Run.Execute(null), ticks: true);
            _modeItems.Add((item, mode));
            _modes.Menu.Add(item);
        }
    }

    private void Refresh()
    {
        var amp = _shell.Amp;
        _widget.IsChecked = _shell.View.IsWidgetShown;
        _mute.IsChecked = amp.IsMuted;
        _mute.IsEnabled = amp.IsConnected;
        _modes.IsVisible = _modeItems.Count > 0;
        _modes.IsEnabled = amp.IsConnected;
        foreach (var (item, mode) in _modeItems) item.IsChecked = mode.IsActive;
        _startup.IsVisible = _shell.CanStartWithWindows;
        _startup.IsChecked = _shell.StartsWithWindows;
    }

    private static NativeMenuItem Item(string header, Action click, bool ticks = false)
    {
        var item = new NativeMenuItem(header) { ToggleType = ticks ? MenuItemToggleType.CheckBox : MenuItemToggleType.None };
        // Done once the menu has closed. A window opened while the menu is still closing can lose
        // the focus to it again, and the panel takes that as its cue to close.
        item.Click += (_, _) => Dispatcher.UIThread.Post(click);
        return item;
    }
}
