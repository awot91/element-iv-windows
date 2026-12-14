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
    private static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(600);

    private readonly IAmp _amp;
    private readonly SettingsStore _store;
    private readonly IStartup _startup;
    private readonly DispatcherTimer _saveTimer = new() { Interval = SaveAfter };
    private bool _hasQuit;

    public Shell(IAmp amp, SettingsStore store, IStartup startup, TimeProvider? clock = null)
    {
        (_amp, _store, _startup) = (amp, store, startup);
        var settings = store.Current;
        amp.Limits = settings.Limits;
        Amp = new AmpViewModel(amp, settings.Modes, simulated: amp is DemoAmp);
        View = new ShellViewModel(Amp, clock) { IsWidgetShown = settings.WidgetShown, IsExpanded = settings.Expanded };
        View.PropertyChanged += OnViewChanged;
        View.SettingsRequested += OpenSettings;
        View.WidgetClosed += OnWidgetClosed;
        Amp.Noticed += OnNoticed;
        _saveTimer.Tick += (_, _) => Save();
    }

    public AmpViewModel Amp { get; }

    public ShellViewModel View { get; }

    // The windows are made when they are first needed: one that is never opened costs nothing.
    public PanelWindow? Panel { get; private set; }

    public WidgetWindow? Widget { get; private set; }

    public NoteWindow? Note { get; private set; }

    public SettingsWindow? Settings { get; private set; }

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

    /// <summary>Shows what was showing when the app was last closed.</summary>
    public void Start()
    {
        if (View.IsWidgetShown) ShowWidget();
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

    /// <summary>Remembers how things stand and closes every window. Asked for twice, it is done once.</summary>
    public void Quit()
    {
        if (_hasQuit) return;
        _hasQuit = true;
        Save();
        Note?.Close();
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
                break;
        }
    }

    private void ShowWidget()
    {
        if (Widget is null)
        {
            var settings = _store.Current;
            Widget = new WidgetWindow { DataContext = View };
            Widget.Restore(Point(settings.WidgetX, settings.WidgetY), Point(settings.PillX, settings.PillY));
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

    /// <summary>A notice is shown in the view that is open. Where none can show it, it gets a note of its own.</summary>
    private void OnNoticed(Notice notice)
    {
        if (View.IsPanelOpen || (View.IsWidgetShown && View.IsExpanded)) return;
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
            Settings = new SettingsWindow { DataContext = new SettingsViewModel(this, _amp as DemoAmp) };
            Settings.Closed += (_, _) => Settings = null;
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
            WidgetX = Widget?.Position.X ?? settings.WidgetX,
            WidgetY = Widget?.Position.Y ?? settings.WidgetY,
            PillX = Widget is null ? settings.PillX : Widget.PillHome?.X,
            PillY = Widget is null ? settings.PillY : Widget.PillHome?.Y,
        });
    }

    private static PixelPoint? Point(int? x, int? y) => x is { } left && y is { } top ? new PixelPoint(left, top) : null;
}
