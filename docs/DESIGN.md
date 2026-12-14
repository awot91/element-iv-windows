# Why it is built this way

Notes on the decisions that are not obvious from the code, in the order somebody reading the
code would ask about them.

## Two projects

`ElementIV.Core` knows nothing about windows. It holds the volume arithmetic (`Volume`), what an
amp can be asked to do (`IAmp`), and an amp that exists only in memory (`DemoAmp`). `ElementIV.App`
is the user interface on top. The split is what makes the rules testable in milliseconds and
without a screen, and it is what lets the real amp replace the simulated one in a single line of
`App.Compose`.

## One view model, two views

The panel and the floating widget are two drawings of one `AmpViewModel`. Neither holds any state
about the amp, so they cannot show different things. `ShellViewModel` holds the rules for which
view shows when (tray click, Float, ×, expand), and knows nothing about windows either: `Shell`
makes the windows follow it. That is why the switching rules have tests that never open a window.

## Controls show what the amp reported

A click does not light a button. It asks the amp, and the button lights when the amp's state says
so (`StateButton.IsOn` is only ever set by a binding). A toggle button would light at the click
and be wrong whenever the amp refused or was slow. The same goes for the level: the bar and the
ring show the level the amp reported, with a small mark where the pointer asked it to go.

## The safety rules live under the interface

`IAmp` promises them, so every caller gets them: the views, the tray menu, anything added later.

- Nothing raises an output above its ceiling.
- An output that is not live is turned down to its start level before it is switched to. Down
  first, then switch: the old level is never heard.
- A mode sets things in a fixed order: down, EQ profile (the one step the amp can refuse, so it
  comes before anything is switched), input, output, switches, up.
- Down is immediate. Up is paced (`MoveTo`), and a newer request replaces an older one, so
  letting go of the bar, turning down, or muting ends a rise at once.
- Upward turns from the wheel or the + button add up to a target that is never more than 6 dB
  above what is heard (`Volume.RiseTarget`). A free-spinning mouse wheel or a held key sends
  dozens of turns a second; without this they would all be carried out.

The amp only takes relative changes of at most 10 dB, so every step is worked out from a level
the amp has reported, never from where the app thinks it is (`Volume.NextStep`).

## Windows that are placed by hand

The panel and the widget have no title bar and are see-through around their rounded corners, so
the app places them itself, in screen pixels (`Placement`, plain arithmetic with tests).

- The panel opens in the corner of the screen where the tray is. Windows does not say where a
  tray icon is, but the working area is the screen without the taskbar, so where the two differ
  is where the taskbar is.
- When the widget changes size, the corner nearest a corner of the screen stays put: a pill
  parked at the bottom opens upwards. Which corner that is, is decided when the widget is put
  somewhere, not again each time, and the pill's own place is remembered while the card is open,
  so collapsing puts it back exactly, even when the card had to be pushed onto the screen.
- The widget's view is never stretched to its window; the window fits the view. A new window is
  made at a size of the system's choosing and reaches the size of its content in steps, and a
  view that stretched would report each step as a change of size.

## The settings file has its own types

`Settings` and the records in it can only be set while they are made, which is what makes them
safe to pass around. The JSON serializer is generated at compile time (no reflection, so the app
can be trimmed and compiled ahead of time), and for such types it passes "nothing" for whatever
a file leaves out: no limits, no modes, and a headphone start level of "off" where the default is
−40 dB. `SettingsFile` and its parts have ordinary settable properties with the defaults written
in, so what a file does not say keeps its default, and the file format does not change by
accident when a type of the app does. The file is written beside itself and moved into place,
so a crash half way leaves the old settings.

## One copy, in the tray

A named mutex makes the app single-instance. Starting it again signals the running copy, which
opens its panel: somebody who starts it twice is looking for it. Closing a view never quits;
Quit is in the tray menu only. Alt+F4 on a view hides it, but a Windows shutdown is never held up.

## Light

Self-contained and trimmed: the publish folder carries only the parts of .NET and Avalonia the
app uses. The windows are made when first needed. Nothing polls: the views change when the amp
says its state changed. The code has no reflection in it, so it can also be compiled ahead of
time, which starts faster and holds less memory; that build has to be made on Windows.

## Tests

- `ElementIV.Core.Tests`: the volume arithmetic (including 20,000 random cases against its
  invariants) and the rules any amp behind `IAmp` has to keep.
- `ElementIV.App.Tests`: the real app on a screen that exists only in memory (Avalonia's headless
  platform). Windows open, are laid out, clicked, scrolled and drawn; nothing is shown. Every view
  is drawn in every state, so a view that names a missing resource fails a test.
- The tests were checked by breaking the code on purpose in a dozen places and confirming that
  each break makes a test fail.

What these tests cannot see is Windows itself: the tray icon, see-through windows, always-on-top,
dragging, the registry entry for starting with Windows. Those need a look on a real PC.
