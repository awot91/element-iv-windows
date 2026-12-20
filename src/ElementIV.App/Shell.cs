using System.ComponentModel;
using Avalonia;
using Avalonia.Threading;
using ElementIV.App.ViewModels;
using ElementIV.App.Views;

namespace ElementIV.App;

/// <summary>
/// Holds the app together: one amp, one view model, and the windows that show it. The rules for
/// what shows when are in <see cref="ShellViewModel"/>; this class makes the windows follow them
/// and remembers how the app was left.
/// </summary>
public sealed class Shell
{
    /// <summary>Two rows of the panel. More would be a list to read, and a mode is for not having to.</summary>
    public const int MaxModes = 10;

    /// <summary>Sync display reads the amp no more often than this, whatever the settings file says.</summary>
    public const int FastestSyncSeconds = 2;

    private static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(600);

    private readonly IAmp _amp;
    private readonly SettingsStore _store;
    private readonly IStartup _startup;
    private readonly DispatcherTimer _saveTimer = new() { Interval = SaveAfter };
    private bool _hasQuit;

    /// <param name="simulated">Whether the views say "Simulated amp"; unless told, they do for the amp in memory.</param>
    public Shell(IAmp amp, SettingsStore store, IStartup startup, TimeProvider? clock = null, bool? simulated = null)
    {
        (_amp, _store, _startup) = (amp, store, startup);
        var settings = store.Current;
        amp.Limits = settings.Limits;
        Amp = new AmpViewModel(amp, settings.Modes, simulated: simulated ?? amp is DemoAmp, clock);
        View = new ShellViewModel(Amp, clock) { IsWidgetShown = settings.WidgetShown, IsExpanded = settings.Expanded };
        View.PropertyChanged += OnViewChanged;
        View.SettingsRequested += OpenSettings;
        View.WidgetClosed += OnWidgetClosed;
        Amp.Noticed += OnNoticed;
        Amp.EditModeRequested += place => EditMode(place);
        Amp.RemoveModeRequested += RemoveMode;
        _saveTimer.Tick += (_, _) => Save();
    }

    public AmpViewModel Amp { get; }

    public ShellViewModel View { get; }

    // The windows are made when they are first needed: one that is never opened costs nothing.
    public PanelWindow? Panel { get; private set; }

    public WidgetWindow? Widget { get; private set; }

    public NoteWindow? Note { get; private set; }

    public SettingsWindow? Settings { get; private set; }

    public ModeEditorWindow? ModeEditor { get; private set; }

    public bool CanStartWithWindows => _startup.IsSupported;

    public bool StartsWithWindows
    {
        get => _startup.IsEnabled;
        set
        {
            _startup.IsEnabled = value;
            StartupChanged?.Invoke();
        }
    }

    public event Action? StartupChanged;

    /// <summary>Sync display: how many seconds apart the amp is read while the widget or the panel is on screen; 0 is off.</summary>
    public int SyncSeconds
    {
        get => _store.Current.SyncSeconds;
        set
        {
            _store.Update(settings => settings with { SyncSeconds = Math.Max(0, value) });
            Follow();
            SyncChanged?.Invoke();
        }
    }

    public event Action? SyncChanged;

    /// <summary>Shows what was showing when the app was last closed.</summary>
    public void Start()
    {
        if (View.IsWidgetShown) ShowWidget();
        Follow();
    }

    /// <summary>The app was started a second time: whoever did that is looking for it.</summary>
    public void ComeForward()
    {
        Widget?.ComeBack();
        View.OpenPanel();
    }

    public void SetLimits(Limits limits)
    {
        Amp.Limits = limits;
        _store.Update(settings => settings with { Limits = limits });
    }

    // ---- The user's modes. The settings file has them; the views and the tray menu follow.

    public IReadOnlyList<Mode> Modes => _store.Current.Modes;

    public bool CanAddMode => Modes.Count < MaxModes;

    public event Action? ModesChanged;

    /// <summary>Opens the editor on the mode at a place in the row, or on a new one.</summary>
    public void EditMode(int? place = null)
    {
        if (_hasQuit) return;
        if (place is { } at ? at < 0 || at >= Modes.Count : !CanAddMode) return;
        View.IsPanelOpen = false;
        ModeEditor?.Close(); // one mode at a time
        var editor = new ModeEditorViewModel(this, place is { } index ? Modes[index] : null);
        var window = new ModeEditorWindow { DataContext = editor };
        editor.Done += window.Close;
        window.Closed += (_, _) =>
        {
            editor.Dispose();
            if (ModeEditor == window) ModeEditor = null;
        };
        ModeEditor = window;
        window.Show();
        window.Activate();
        Amp.Attend(); // the editor offers what the amp has: its profiles, its level, how it is set
    }

    /// <summary>
    /// Puts a mode in the place of the one it was made from, or at the end if it is new. The one it
    /// was made from is found again by what it is, because the row may have changed in the meantime.
    /// </summary>
    public void SaveMode(Mode? was, Mode mode)
    {
        var modes = Modes.ToList();
        var at = was is null ? -1 : modes.FindIndex(other => ReferenceEquals(other, was));
        if (at >= 0) modes[at] = mode;
        else if (modes.Count < MaxModes) modes.Add(mode);
        else return;
        SetModes(modes);
    }

    public void RemoveMode(Mode mode) => RemoveMode(Modes.ToList().FindIndex(other => ReferenceEquals(other, mode)));

    public void RemoveMode(int place)
    {
        if (place < 0 || place >= Modes.Count) return;
        var modes = Modes.ToList();
        modes.RemoveAt(place);
        SetModes(modes);
    }

    /// <summary>Moves a mode one place towards the start of the row (−1) or its end (+1).</summary>
    public void MoveMode(int place, int by)
    {
        var to = place + by;
        if (place < 0 || place >= Modes.Count || to < 0 || to >= Modes.Count) return;
        var modes = Modes.ToList();
        (modes[place], modes[to]) = (modes[to], modes[place]);
        SetModes(modes);
    }

    private void SetModes(IReadOnlyList<Mode> modes)
    {
        _store.Update(settings => settings with { Modes = modes });
        Amp.SetModes(modes);
        ModesChanged?.Invoke();
    }

    /// <summary>Remembers how things stand and closes every window. Asked for twice, it is done once.</summary>
    public void Quit()
    {
        if (_hasQuit) return;
        _hasQuit = true;
        Save();
        Note?.Close();
        ModeEditor?.Close();
        Settings?.Close();
        Panel?.Quit();
        Widget?.Quit();
    }

    private void OnViewChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.IsWidgetShown) when !_hasQuit:
                if (View.IsWidgetShown)
                {
                    ShowWidget();
                    Amp.Attend();
                }
                else Widget?.Hide();
                Follow();
                Save();
                break;
            case nameof(ShellViewModel.IsExpanded):
                SaveSoon();
                break;
            case nameof(ShellViewModel.IsPanelOpen) when !_hasQuit:
                if (View.IsPanelOpen)
                {
                    (Panel ??= new PanelWindow { DataContext = View }).Open();
                    Amp.Attend();
                }
                else Panel?.Hide();
                Follow();
                break;
        }
    }

    /// <summary>
    /// Sync display reads the amp while somebody can see what it shows: while the widget or the
    /// panel is on screen. With the app in the tray only, the amp is read when somebody asks.
    /// </summary>
    private void Follow()
    {
        var seconds = _store.Current.SyncSeconds;
        var onScreen = View.IsWidgetShown || View.IsPanelOpen;
        _amp.Follow(seconds > 0 && onScreen && !_hasQuit ? TimeSpan.FromSeconds(Math.Max(FastestSyncSeconds, seconds)) : null);
    }

    private void ShowWidget()
    {
        if (Widget is null)
        {
            var settings = _store.Current;
            Widget = new WidgetWindow { DataContext = View };
            Widget.Restore(Point(settings.WidgetX, settings.WidgetY), Size(settings.WidgetWidth, settings.WidgetHeight), Point(settings.PillX, settings.PillY));
            Widget.Moved += SaveSoon;
        }
        Note?.Dismiss();
        Widget.Show();
    }

    private void OnWidgetClosed()
    {
        if (_store.Current.ToldAboutTray) return;
        _store.Update(settings => settings with { ToldAboutTray = true });
        Tell(new Notice(NoticeKind.Info, "Still running", "Click the tray icon for the panel. Right-click it for the menu, where Quit is."));
    }

    /// <summary>
    /// A notice is shown in the view that is open. Where none can show it, it gets a note of its
    /// own. That an output came on turned down, the pill can say itself, in place of its bar.
    /// </summary>
    private void OnNoticed(Notice notice)
    {
        if (View.IsPanelOpen || (View.IsWidgetShown && (View.IsExpanded || notice.TurnedDownFrom is not null))) return;
        Tell(notice);
    }

    private void Tell(Notice notice)
    {
        if (_hasQuit) return;
        if (Note is null)
        {
            Note = new NoteWindow();
            Note.Closed += (_, _) => Note = null;
        }
        if (Widget is { IsVisible: true } pill && pill.Screens.ScreenFromWindow(pill) is { } here)
        {
            var beside = new PixelRect(pill.Position, WindowGeometry.ToPixels(pill.ClientSize, pill.DesktopScaling));
            Note.Tell(notice, here.Scaling, size => Placement.Beside(beside, size, here.WorkingArea));
        }
        else if ((Note.Screens.Primary ?? Note.Screens.All.FirstOrDefault()) is { } screen)
        {
            Note.Tell(notice, screen.Scaling, size => Placement.NearTray(screen.Bounds, screen.WorkingArea, size));
        }
    }

    private void OpenSettings()
    {
        if (_hasQuit) return;
        View.IsPanelOpen = false;
        if (Settings is null)
        {
            var settings = new SettingsViewModel(this, _amp as DemoAmp);
            Settings = new SettingsWindow { DataContext = settings };
            Settings.Closed += (_, _) =>
            {
                settings.Dispose();
                Settings = null;
            };
        }
        Settings.Show();
        Settings.Activate();
    }

    /// <summary>While the widget is being dragged its position changes many times a second; it is written once it rests.</summary>
    private void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Save()
    {
        _saveTimer.Stop();
        _store.Update(settings => settings with
        {
            WidgetShown = View.IsWidgetShown,
            Expanded = View.IsExpanded,
            // As the widget rests, which is not always where it is at this moment (WidgetWindow.Rest).
            WidgetX = Widget is null ? settings.WidgetX : Widget.Rest?.X ?? Widget.Position.X,
            WidgetY = Widget is null ? settings.WidgetY : Widget.Rest?.Y ?? Widget.Position.Y,
            WidgetWidth = Widget is null ? settings.WidgetWidth : Widget.Rest?.Width,
            WidgetHeight = Widget is null ? settings.WidgetHeight : Widget.Rest?.Height,
            PillX = Widget is null ? settings.PillX : Widget.PillHome?.X,
            PillY = Widget is null ? settings.PillY : Widget.PillHome?.Y,
        });
    }

    private static PixelPoint? Point(int? x, int? y) => x is { } left && y is { } top ? new PixelPoint(left, top) : null;

    private static PixelSize? Size(int? width, int? height) => width is > 0 && height is > 0 ? new PixelSize(width.Value, height.Value) : null;
}
