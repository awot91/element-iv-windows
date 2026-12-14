using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace ElementIV.App.Controls;

/// <summary>
/// A button that shows a state it does not own. It is lit while <see cref="IsOn"/>, and only its
/// binding changes that: a click asks the amp, and the button lights once the amp says it is so.
/// A toggle button would light at the click and be wrong whenever the amp refused.
/// </summary>
public class StateButton : Button
{
    public static readonly StyledProperty<bool> IsOnProperty = AvaloniaProperty.Register<StateButton, bool>(nameof(IsOn));

    static StateButton() => IsOnProperty.Changed.AddClassHandler<StateButton>((button, change) =>
    {
        var (was, now) = (change.GetOldValue<bool>(), change.GetNewValue<bool>());
        button.PseudoClasses.Set(":on", now);
        ControlAutomationPeer.FromElement(button)?.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, State(was), State(now));
    });

    public bool IsOn
    {
        get => GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private static ToggleState State(bool on) => on ? ToggleState.On : ToggleState.Off;

    /// <summary>Tells a screen reader whether the button is on, which the colour tells everybody else.</summary>
    private sealed class Peer(StateButton owner) : ButtonAutomationPeer(owner), IToggleProvider
    {
        public ToggleState ToggleState => State(owner.IsOn);

        public void Toggle() => Invoke();
    }
}
