namespace ElementIV;

/// <summary>
/// The amp as the app sees it: a state to show and the things a user can ask for. Every request
/// goes through one queue, one after the other, and comes back once the amp has done it or refused.
/// </summary>
public interface IAmp : IAsyncDisposable
{
    AmpState State { get; }

    Limits Limits { get; set; }

    /// <summary>Raised whenever <see cref="State"/> has changed. May come on any thread.</summary>
    event Action<AmpState>? Changed;

    /// <summary>Raised for things the user should be told once. May come on any thread.</summary>
    event Action<Notice>? Noticed;

    /// <summary>Starts looking for the amp. Returns at once; <see cref="Changed"/> tells the rest.</summary>
    void Start();

    /// <summary>
    /// Turns the live output up or down by this much: a click of a button, a notch of the wheel.
    /// Down is at once. Up goes at the pace of <see cref="MoveTo"/>, never more than
    /// <see cref="Volume.MaxLeadDb"/> ahead of what is heard and never above the ceiling.
    /// </summary>
    Task Nudge(double deltaDb);

    /// <summary>Moves the live output to a level, down at once and up at a pace that leaves time to let go. A newer target replaces an older one.</summary>
    Task MoveTo(double targetDb);

    /// <summary>Ends a rise where it is: the pointer has let go. A step that is already on its way to the amp still lands.</summary>
    Task Hold();

    Task SetMuted(bool muted);

    Task Select(Output output);

    Task Select(Input input);

    Task SetLoudness(bool on);

    Task SetCrossfeed(bool on);

    Task SetLed(bool on);

    Task Select(DacFilter filter);

    Task ActivateProfile(string id);

    /// <summary>
    /// What a press of a mode does. It sets the mode. Or, when the mode is in use already, a
    /// press would find nothing to set, and it is remembered how the amp was set before modes
    /// were picked (<see cref="Mode.LeadsBack"/>), it goes back to that.
    /// </summary>
    Task Run(Mode mode);

    /// <summary>Reads everything again: the amp does not report what is changed on its own knob.</summary>
    Task Refresh();

    /// <summary>
    /// Sync display: reads the amp every <paramref name="every"/> and keeps its port open in
    /// between, so that a change made on the amp's knob, on its front panel or in JDS Labs Core
    /// shows up without anybody asking. Null stops it, and the port is given back after the usual
    /// wait. Returns at once.
    /// </summary>
    void Follow(TimeSpan? every);

    /// <summary>
    /// Reads again what is no longer fresh, waits for it and says how the amp is set. For what is
    /// about to be written down, as a mode is from the way the amp is set. It does not throw: an
    /// amp that cannot be reached shows in the state.
    /// </summary>
    Task<AmpState> Read();
}
