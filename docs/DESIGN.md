# Why it is built this way

Notes on the decisions that are not obvious from the code, in the order somebody reading the
code would ask about them.

## Two projects

`ElementIV.Core` knows nothing about windows. It holds the volume arithmetic (`Volume`), what an
amp can be asked to do (`IAmp`), the Element IV behind that (`Serial/ElementAmp`), and an amp that
exists only in memory (`DemoAmp`, which the app drives when started with `--simulate`).
`ElementIV.App` is the user interface on top. The split is what makes the rules testable in
milliseconds and without a screen, and it is why the real amp could replace the simulated one in
a single line of `App.Compose`.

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

## The amp code is a port of the plugin's

The code that talks to the Element IV is a port of the Stream Deck plugin's, which has been used
with the real amp. The port keeps the plugin's layers, its timings and what it puts on the wire,
and the plugin's end-to-end scenarios became its tests. There are three layers, and each knows
only the one below it:

- `ISerialDriver` and `ISerialLine`: bytes in, bytes out, and a port that can close by itself.
  `SystemSerialDriver` is the real one, on .NET's `SerialPort`. The tests put a simulated amp in
  its place.
- `ElementDevice`: one command and its answer. JSON ended by a NUL character at 115200 baud,
  commands 200 ms apart, each reply matched to its command by an ID, 2.5 seconds to answer.
- `ElementAmp`: the amp as the app sees it (`IAmp`). Readings, the queue, the safety rules,
  losing the amp and finding it again.

The firmware answers one buffered command per terminator, and it keeps what it was sent without
one, even across sessions. So a port that has just been opened is flushed with bare terminators
before the first command. And when a reply is not the one that was waited for, the buffer is
drained and the waiting command's own reply is picked out by its ID.

Two things differ from the plugin on purpose. Replies and answers are counted where the plugin
compares times, because two of them can fall into the same millisecond. And when the self-test
has to put a group of settings back, it writes the values read before the test.

Left out: the plugin's search for other framings and baud rates when nothing answers, showing a
change before the amp confirms it (the controls here show what the amp reported), pinning the
USB audio mode, sending raw JSON, and refreshing on a timer. The plugin also resets the port's
settings with `mode` before opening it on Windows, because the serial library it uses leaves some
of them as it finds them; `SerialPort` sets all of them itself.

## One thread for the amp

The plugin is JavaScript: one thread, and code runs undisturbed until it waits for something.
Much of its correctness rests on that. A reading that is taken and acted on without a wait in
between cannot have changed in between.

The port keeps that property instead of replacing it with locks. `AmpLoop` is one thread with its
own synchronization context. Everything in the amp code continues on that thread after a wait,
and bytes from the port, timers and requests from the user interface are all handed to it. The
user interface thread never waits for the port: it asks, and hears back through `Changed`.

Shutting down takes its turn like everything else, and it is final. The port is closed after
whatever is in progress, not under it, so a mode is not cut off between two of its commands. And
it is closed for good (`ElementDevice.Shut`): a request that is still on its way from the user
interface fails instead of opening the port again, which would leave it open with the loop gone
and nobody to close it. In the app that would not show, because Windows closes the port when the
app ends. It showed in a test that starts a second amp where the first had just been shut down,
and only on a busy machine.

## What is known about the amp is a reading with an age

The amp answers questions and never reports a change by itself, and it has a knob of its own. So
nothing the app knows about it is simply true; it was true when it was read. Whoever acts on a
reading says how old it may be:

- Turning down acts on any reading. At worst the amp is quieter than the app thought.
- Turning up first asks the amp how loud it is, unless it said so within the last 2.5 seconds.
  The ceiling has to hold against the real level.
- A switch of outputs reads the level of the output it is going to in that same operation.
- After a pause, a turn of the wheel first asks which output is live.

What takes several commands (read, turn down, switch, read again) runs through one queue, so two
presses cannot mix their commands.

## A volume step runs exactly once

The amp takes only relative steps. If the answer to a step is lost and the step is sent again,
it may be applied twice. So a step is never repeated. The level is read instead, and the level
tells whether the amp had heard the step.

## Taking turns with other programs

Only one program can have a serial port open. The app opens it when something is asked of the amp
and gives it back two seconds after the last use (`DeviceTimings.IdleClose`), so the Stream Deck
plugin or JDS Labs Core can have the amp in between.

The price is that the app cannot watch the amp. The views are read again when they get attention
(the panel opens, the pointer enters the widget) and after each of the app's own actions.

An amp that is switched off is looked for by reading the list of ports only, every 2 to 8
seconds. A port that is busy or silent is tried again at growing intervals of up to 30 seconds,
because trying means opening it, and somebody else may be using it.

## The self-test

Firmware versions differ in how they take a settings write: one setting alone or its whole group,
a plain value or a wrapped one, and whether "Audition" (a change that is not stored) works for
settings other than the EQ. At the first contact, and again when the firmware version changes,
the app finds out on the amp itself. It writes the screen contrast with the value it already has
and checks that the neighbours are untouched, and it moves the output offset all the way down and
back with Audition, which is half a second of silence. What it finds is kept in the settings file.
The output switch is not tried: switching outputs blind could put sound on headphones at full level.

## Modes are the user's own

The app comes without modes. One is made in the editor, a window of its own, and from then on it
is shown in the panel, the widget, the tray menu and the list in Settings.

- **One place keeps them.** The settings file has the modes. `Shell.SetModes` writes it and then
  hands the list to the amp's view model, which both views and the tray menu follow. Nobody else
  keeps a list, so there is nothing to get out of step.
- **The editor works on a copy.** `ModeEditorViewModel` holds what is being picked and touches
  nothing until Save. It never writes to the amp: making a mode must not change what is playing.
- **"Leave" comes first.** Everything a mode can set starts on "Leave", so a mode changes only
  what was picked for it. `Mode` already had that shape (values that may be missing, and
  `Switch.Leave`); the editor makes it visible. A mode that sets nothing cannot be saved.
- **Two things come from the amp.** The EQ profiles to pick from are the amp's own, and it keeps
  them for each output, so the list follows the output the mode ends on. And "Use what the amp is
  set to" asks the amp first, because the app does not watch the amp and its own knob may have
  been used since. `IAmp.Refresh` would not do for that: it starts a reading and returns, which
  is right for a view that redraws when the reading arrives. `IAmp.Read` waits for the reading
  and hands back the state, and it does not throw: an amp that cannot be reached shows in the
  state, and nothing is taken over from it.
- **The level is left out of that.** How loud it happens to be right now is rarely part of what
  a mode is for, and a level in a mode is the one setting that can startle. It is set on purpose,
  with its own button, starting from where the amp is.
- **A level in a mode** stops at the ceiling of the output it is for, in the editor and again
  when the mode is used. In the editor one function says what is allowed (`Allowed`), and what
  is shown and saved is the level that was set, as far as it is allowed right now. So the rule
  holds whichever of the three moves: the level, the mode's output, or the ceiling in Settings
  while the editor is open. What was set is kept: a level cut off by the headphones' ceiling is
  back when the mode is switched to the speakers again.
- **A changed mode goes back by what it is, not by where it was.** The row can change while the
  editor is open, so the mode it was opened on is found again by identity. If it has been removed
  in the meantime, saving adds it at the end.
- **One editor.** Opening another mode replaces the editor that is open; what was picked there
  and not saved is dropped, as with Cancel.
- **Words in one place.** `ModeText` has what a mode goes by without a title (its symbol), the
  short line of the list and the sentence in the editor.

There can be ten modes: two rows of the panel. More would be a list to read, and a mode is for
not having to.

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
- What is remembered between runs is where the widget was and how large it was there. Right
  after a start the card is shorter than it was left: what the amp has, its EQ profiles for one,
  is not on it until the amp has been read. With the size, the corner that stays put can be put
  back where it was, and the card grows into the place it was left in. With the top left alone,
  a card in the lower half of the screen came up one line higher at every start.

Settings and the mode editor are ordinary windows with a title bar, as tall as what is in them.
Modes make Settings taller, and on a laptop that is soon more than the screen has:

- Neither is ever taller than the screen it is on (`WindowGeometry.KeepOnScreen`); what does
  not fit is scrolled to. In the editor only the rows scroll. Delete, Cancel and Save are docked
  under them, because a window whose Save is out of sight looks like one that cannot be saved.
- A window grows downwards. One that grows past the bottom of the screen is moved up by as much
  as that takes (`StayOnScreen`), and not sideways: where the user put it is otherwise theirs.

## The settings file has its own types

`Settings` and the records in it can only be set while they are made, which is what makes them
safe to pass around. The JSON serializer is generated at compile time (no reflection, so the app
can be trimmed and compiled ahead of time), and for such types it passes "nothing" for whatever
a file leaves out: no limits, no modes, and a headphone start level of "off" where the default is
−40 dB. `SettingsFile` and its parts have ordinary settable properties with the defaults written
in, so what a file does not say keeps its default, and the file format does not change by
accident when a type of the app does. The file is written beside itself and moved into place,
so a crash half way leaves the old settings.

The app comes without modes; they are the user's own. The 0.1.0 preview had five examples and
wrote them into its file with everything else. A file from the preview (one that names no port)
that holds exactly those five is read as holding none, because nobody made them.

## One copy, in the tray

A named mutex makes the app single-instance. Starting it again signals the running copy, which
opens its panel: somebody who starts it twice is looking for it. Closing a view never quits;
Quit is in the tray menu only. Alt+F4 on a view hides it, but a Windows shutdown is never held up.

## Light

Self-contained and trimmed: the publish folder carries only the parts of .NET and Avalonia the
app uses. The windows are made when first needed. Nothing polls: the views change when the amp
code says its state changed, and the amp is asked only when somebody uses the app. The code has
no reflection in it, so it can also be compiled ahead of time, which starts faster and holds less
memory; that build has to be made on Windows.

## Tests

- `ElementIV.Core.Tests`: the volume arithmetic (including 20,000 random cases against its
  invariants) and the rules any amp behind `IAmp` has to keep.
- The amp code runs against a simulated Element IV that stands in for the serial driver
  (`Sim/SimElement`, a port of the plugin's). It has the firmware's framing and the things that go
  wrong with the real one: the cable pulled, the port in use, replies lost or cut short, leftovers
  in the buffer, a firmware that resets a setting's neighbours, one that refuses Audition. The
  scenarios are the plugin's end-to-end tests, as far as they are about the amp.
- `ElementIV.App.Tests`: the real app on a screen that exists only in memory (Avalonia's headless
  platform). Windows open, are laid out, clicked, scrolled and drawn; nothing is shown. Every view
  is drawn in every state, so a view that names a missing resource fails a test. `RealAmpTests`
  runs the whole app, with the real amp code, against the simulated amp.
- A control is tested by a click where it is drawn, not by calling what is behind it. The list of
  EQ profiles in the widget was the one control whose test called the command instead, and it
  was the one control that did not work: a click on a profile closed the list first, which took
  the row out of the window in the middle of its own click, and nothing was picked
  (`Pickers.CloseAfterClick` is the repair).
- The tests were checked by breaking the code on purpose, in 107 places so far, and confirming
  that each break makes a test fail.

What these tests cannot see:

- `SystemSerialDriver`, about 150 lines between the amp code and the real port. It needs a serial
  port, and the part that tells the amp's port from others needs Windows' registry.
- The real amp. The simulated one is built from what the plugin learnt about it.
- Windows itself: the tray icon, see-through windows, always-on-top, dragging, the registry entry
  for starting with Windows.

Those need a run on a real PC with the amp connected.
