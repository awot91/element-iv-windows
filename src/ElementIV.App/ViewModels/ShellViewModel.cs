using System.Windows.Input;

namespace ElementIV.App.ViewModels;

/// <summary>
/// Which views are showing, and the rules for switching between them. The floating widget and the
/// panel at the tray are two views of one amp (<see cref="Amp"/>); the tray icon is always there.
/// Nothing in here knows about windows: <see cref="Shell"/> shows and hides them to match.
/// </summary>
public sealed class ShellViewModel : Observable
{
    /// <summary>
    /// A click on the tray icon while the panel is open first takes the focus away from the panel,
    /// which closes it, and is then reported as a click. Without this allowance that click would
    /// open the panel again and the icon could never close it.
    /// </summary>
    public static readonly TimeSpan ClickAllowance = TimeSpan.FromMilliseconds(400);

    private readonly TimeProvider _clock;
    private bool _isWidgetShown;
    private bool _isExpanded;
    private bool _isPanelOpen;
    private long? _panelLostFocusAt;

    public ShellViewModel(AmpViewModel amp, TimeProvider? clock = null)
    {
        Amp = amp;
        _clock = clock ?? TimeProvider.System;
        Float = new Command(ToggleFloat);
        HideWidget = new Command(CloseWidget);
        ToggleExpanded = new Command(() => IsExpanded = !IsExpanded);
        OpenSettings = new Command(() => SettingsRequested?.Invoke());
        ClosePanel = new Command(() => IsPanelOpen = false);
    }

    public AmpViewModel Amp { get; }

    /// <summary>The floating widget is on screen. False: the app is in the tray only.</summary>
    public bool IsWidgetShown
    {
        get => _isWidgetShown;
        set => Set(ref _isWidgetShown, value);
    }

    /// <summary>The widget shows everything; false: it is the pill.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (Set(ref _isExpanded, value)) Raise(nameof(IsPill));
        }
    }

    public bool IsPill => !_isExpanded;

    /// <summary>The panel at the tray is open.</summary>
    public bool IsPanelOpen
    {
        get => _isPanelOpen;
        set => Set(ref _isPanelOpen, value);
    }

    /// <summary>The panel's "Float" button: brings the widget back, or sends it away.</summary>
    public ICommand Float { get; }

    /// <summary>The widget's ×.</summary>
    public ICommand HideWidget { get; }

    public ICommand ToggleExpanded { get; }

    public ICommand OpenSettings { get; }

    public ICommand ClosePanel { get; }

    public event Action? SettingsRequested;

    /// <summary>The widget was closed with its ×, which hides it and leaves the app running in the tray.</summary>
    public event Action? WidgetClosed;

    /// <summary>A left click on the tray icon: always the panel, whether the widget is showing or not.</summary>
    public void TrayClicked()
    {
        if (IsPanelOpen) IsPanelOpen = false;
        else if (_panelLostFocusAt is not { } at || _clock.GetElapsedTime(at) > ClickAllowance) IsPanelOpen = true;
    }

    /// <summary>The panel closes when the user turns to something else, as a flyout does.</summary>
    public void PanelLostFocus()
    {
        if (!IsPanelOpen) return;
        _panelLostFocusAt = _clock.GetTimestamp();
        IsPanelOpen = false;
    }

    /// <summary>Asked to show itself, by a second start of the app or by "Open panel" in the menu.</summary>
    public void OpenPanel() => IsPanelOpen = true;

    private void ToggleFloat()
    {
        if (IsWidgetShown) { IsWidgetShown = false; return; }
        IsWidgetShown = true;
        IsPanelOpen = false; // the widget is what was asked for; the panel would only cover it
    }

    private void CloseWidget()
    {
        if (!IsWidgetShown) return;
        IsWidgetShown = false;
        WidgetClosed?.Invoke();
    }
}
