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
about the amp, so they cannot show different things. Since the redesign they even share their
drawing: the card the widget opens into and the panel at the tray are one view, `AmpCard`, under
two headers (collapse and hide in the widget, Float in the panel). `ShellViewModel` holds the rules for which
view shows when (tray click, Float, ×, expand), and knows nothing about windows either: `Shell`
makes the windows follow it. That is why the switching rules have tests that never open a window.

## Controls show what the amp reported

A click does not light a button. It asks the amp, and the button lights when the amp's state says
so (`StateButton.IsOn` is only ever set by a binding). A toggle button would light at the click
and be wrong whenever the amp refused or was slow. The same goes for the level: the bar and the
dial show the level the amp reported. Where it is going is shown apart from that: the thumb is
where the pointer asks the level to go, or where a rise is heading, and a dim arc runs from what
is heard to there. The amp code says where a rise is heading in its state (`AmpState.RisingTo`),
because a rise from the wheel or + is paced there, out of the views' sight.

## The safety rules live under the interface

`IAmp` promises them, so every caller gets them: the views, the tray menu, anything added later.

- Nothing raises an output above its ceiling.
- An output that is not live is turned down to its start level before it is switched to. Down
  first, then switch: the old level is never heard.
- A mode sets things in a fixed order: down, EQ profile (the one step the amp can refuse, so it
  comes before anything is switched), input, output, switches, up. Going back from a mode keeps
  to the same order (see "A second click goes back").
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

### Sync display

Since the amp never says that its knob was turned, the only way to follow it is to keep asking.
That is a setting, off at first, because asking every few seconds means keeping the port: JDS
Labs Core cannot connect meanwhile, the same trade the Stream Deck plugin's Sync display makes.

- The app asks the amp to be followed (`IAmp.Follow`) only while the widget or the panel is on
  screen. From the tray alone nobody would see what was read.
- While it follows, the port stays open between reads (`ElementDevice.Hold`), instead of being
  opened again every few seconds. Stopping lets the usual wait run, and the port is given back.
- A round reads the settings, both outputs' levels and the EQ profiles, unless they were read
  within half the interval: what was read for the user a moment ago is not read twice. The other
  output's level is shown beside its switch, so it is read with every reading, not only before a
  switch.
- A round waits its turn in the one queue, so it never comes between the commands of a press.
- While the amp cannot be reached, following adds nothing: looking for it again keeps its own
  pace (looking at the list of ports, for an amp that is unplugged). Once it is back, the reads go
  on.
- The interval is 2, 5 or 10 seconds in the app; a settings file cannot make it shorter than 2.

### "Connected" and "Updated 4 min ago"

The header says which of the two the views show: a reading taken just now, or one with an age.
The state has whether the port is open (`AmpState.PortOpen`) and, while it is closed, when the amp
last answered (`AmpState.ReadAt`). The time is left out while the port is open, where it would
change at every answer and every one of them would be a new state for the views to draw. While
the amp cannot be reached, the views keep showing that last reading, greyed, with its age under
the level: what the amp was set to is still worth seeing, and the controls take no clicks.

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

## A second click goes back

A click on a mode that is lit puts the amp back the way it was before modes were picked.

- **One setup is remembered, not a row of them.** After Game, then Movies, then Music, a second
  click on Music goes to the setup from before Game, not to Movies. Stepping back through the
  modes one by one was the first idea and was turned down: the point of the second click is
  "what I had", and that is one thing.
- **Only what modes changed is kept** (`Home`). A mode pressed from a setup of the user's own
  starts a new record; every further mode adds what it changes, and what is in there already
  stays, because it is older and so it is from before (`Home.With`). A record with nothing in it
  is not kept: a mode the amp was already set like has nothing to go back to.
- **What a mode changed is found by looking**, not by reading its fields: everything a mode can
  change is noted before and after (`ElementAmp.Snapshot`), and the difference is recorded. An
  EQ profile can bring its own loudness and crossfeed along, and those are put back as well. One
  thing is recorded that did not change: the level of the output that was left, because that is
  the loudest it may be when it comes back.
- **The record is good while the last mode is still in use** (`Home.IsAlive`). It holds what that
  mode sets (`Via`), so this is asked the way "is the mode lit" is, and it has the same answer
  when the app has been closed in between or the mode has been edited since. Anything set
  by hand that takes the last mode out of use ends it, and the next mode starts a new record
  from where the amp is then. Turning the volume does not, because the volume does not count
  for a mode being lit.
- **The amp is asked first.** Whether the mode is in use, and whether the record is still good,
  is decided on a reading taken for the press, not on what the views show. The app does not
  watch the amp, and its own knob may have been used since.
- **Back in the order a mode is set in** (`ElementAmp.GoHome`): down first; the EQ profiles of
  both outputs, the step that can be refused, before anything is switched; loudness and
  crossfeed of the output that is left while it is still the live one; input; output; the other
  switches and the LED; up last.
- **The levels in the record are limits, not goals.** Everything else is simply put back, but
  the record can be many modes old, and a level is the one setting that can startle. A day of
  going from mode to mode, other headphones since the morning, and then a click that takes the
  output being listened to back up to the morning's level: that must not happen. So no output is
  left louder than it was before the modes, and one is turned up in two cases only. An output
  that comes back has been turned down to the level an output may come on at, and is turned up
  again to where it was set a moment ago, which undoes the app's own step and nothing else. And
  if the mode that was set last put a level of its own in place of another (`Home.Own`, replaced
  by every further mode), that one is brought back: taking back "Night at −45 dB" is what the
  second click on Night asks for, which cannot be said of a level from three modes ago. Both stop
  at the ceiling. The output that is not live at the end is only ever turned down.
- **A press goes back only when it would find nothing to set** (`Mode.LeadsBack`). The level does
  not count for a mode being lit, so Day at −25 dB and Night at −45 dB are lit together, and a
  click on Night while Day is set has to turn the volume down. A lit mode with a level therefore
  leads back only while the output is at that level. The exception is the mode that was set
  last: where its level has been turned to since is the volume control's business, and its
  second click goes back from wherever that is. The state says which mode that is
  (`AmpState.BackFrom`), so the views and the amp code ask the same function, and a lit mode's
  tooltip says "Click again to go back" only where a click does.
- **A refusal loses nothing.** If a profile to go back to is gone, the way back stops before
  anything is switched, the notice says why, and the record is kept. A mode that cannot be set
  leaves the record as it was, too.
- **A mode that is only a level** is in use while the live output is at that level, or at the
  ceiling if it asks for more. Before this it counted as always in use, which made it lit all the
  time and would have made every click on it a click to go back.
- **It is kept with the other things the app remembers about the amp** (`AmpMemory.Home`,
  `amp.home` in the settings file), so it is still there after a restart. The Stream Deck plugin
  keeps its own in the same way. The two are not shared.
- **The demo amp has the same rule**, so the app behaves the same with `--simulate` and in the
  tests of the views.
- **What it does not cover.** A mode that fails half-way (the cable pulled between two of its
  steps) leaves the amp between two setups, and nothing is recorded for it. The next press of the
  mode completes it and remembers the setup it starts from then, so what the failed press had
  already changed is not gone back to. A way back that fails before anything was switched keeps
  its record, and the next press tries again. One that fails later leaves the mode out of use,
  so the next press sets the mode again, from where the amp is then.

Writing the way back turned up a fault in the way there. Input and output are in the same group
of the amp's settings, and firmware that resets what a write leaves out is sent the whole group,
as it was read. Two such writes in a row from one reading, and the second takes back the first:
a mode that set both input and output ended on the old input. The group is now read again in
between (`ElementAmp.Reread`), on that firmware only.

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
- That corner is a fact of its own (`WidgetWindow._corner`), and only the user moves it. What the
  widget shows does not always fit between the corner and the edge of the screen: a notice on a
  card that just fitted, or on a small screen any notice at all. Then the window is pushed onto
  the screen, and it is placed from its corner again at the next change of size. Up to 0.4.0 it
  was placed from wherever the window was, so a card that a notice had pushed away stayed there
  when the notice went: on a laptop the widget moved by itself, once, by as much as it took to
  make room for notices.
- The widget's view is never stretched to its window; the window fits the view. A new window is
  made at a size of the system's choosing and reaches the size of its content in steps, and a
  view that stretched would report each step as a change of size.
- What is remembered between runs is where the widget was and how large it was there. Right
  after a start the card is shorter than it was left: what the amp has, its EQ profiles for one,
  is not on it until the amp has been read. With the size, the corner that stays put can be put
  back where it was, and the card grows into the place it was left in. With the top left alone,
  a card in the lower half of the screen came up one line higher at every start.
- It is remembered as it rests (`WidgetWindow.Rest`): not where it is while it is pushed away
  from its corner, and not as tall as a notice makes it for five seconds. The corner is worked
  out again from that at the next start, and a card with a notice on it can have its middle on
  the other side of the screen's middle, which would make it a card that hangs from the bottom.
  An app that is quit in such a moment comes back with the widget where it was before it.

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

## Installing

The installer (Inno Setup, `packaging/ElementIV.iss`) is for one user and needs no administrator
rights. The app goes to `%LocalAppData%\Programs\Element IV`, always the same place, so a newer
version replaces it there. The zip stays, for a copy that runs from a folder.

- While the app runs it holds the single-instance lock. The installer and the uninstaller look
  for that lock (`AppMutex`) and ask for the app to be quit, instead of replacing files in use.
- "Start with Windows" belongs to the app, so the installer has no box for it. Uninstalling
  removes the Run entry only when it points at the installed copy; the entry of a copy from the
  zip stays. The app itself counts the entry the same way: only one that points at the running
  copy.
- The settings folder is the app's, so uninstalling leaves it, and a reinstall finds the modes.
- No publisher name and no web address go into Windows' list of apps.
- Nothing is signed, so Windows warns the first time, as it does for the zip.

`packaging/Test-Installer.ps1` checks this on Windows in CI. The installer stops while the lock is
held; it installs, and installs over itself; uninstalling takes away a Run entry of its own copy,
keeps one of another copy, and leaves the settings.

The app's icon is the Element IV picture from the Stream Deck plugin. The tray has its own: the amp
cut out of that picture and put on white, because the dark picture all but disappears at 16 px on
a dark taskbar. Both pictures are in `packaging/icons`; the `.ico` files are those pictures scaled
to each size Windows draws them at.

## The look

The look follows a design that was drawn for the app first and approved before any of it was
built, state by state: the pill and the card listening, rising, muted, out of reach, with a
ceiling, with ten modes, with the EQ list open. `ScreenTests` puts the app into each of those
states and draws it, so it can be laid beside the design.

- Near-black surfaces, warm white for what is written, the amber of the amp's own ring for what is
  lit, and green or amber for the dot in the header. The colours are in `Styles/Theme.axaml`.
- Barlow for words and its semi-condensed cut for numbers, with figures of equal width so a level
  does not shift as it changes. Both come with the app (`Assets/Fonts`, under the SIL Open Font
  License), so it looks the same on every PC.
- The dial (`Controls/Dial.cs`) is drawn for one size, 328 by 212, the card's width: a scale from
  −80 to 0 dB, the track up to the ceiling and dots past it, a stop across the ring at the ceiling,
  and the numbers of the scale, those near the ceiling making way for its own. The pill's bar
  (`Controls/LevelSlider.cs`) has the same parts in a line.
- Out of reach, the dial stands back by its colours, each as it would look at 60 % on the card,
  rather than by drawing at 60 %: drawn see-through, the parts that lie on top of one another
  would show through each other.
- That headphones came on turned down is said where the level is ("turned down from −28.0"),
  and in the pill for a few seconds in place of the bar, rather than in a notice of its own. Other
  notices (a command refused) still get a block at the bottom of the card, or a note beside the
  pill.

## Light

Self-contained and trimmed: the publish folder carries only the parts of .NET and Avalonia the
app uses. The windows are made when first needed. Nothing polls unless Sync display is on: the
views change when the amp code says its state changed, and the amp is asked only when somebody
uses the app. One timer runs, every 20 seconds, to turn "Updated just now" into "Updated 1 min
ago"; it does not touch the amp. The code has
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
- The tests were checked by breaking the code on purpose, in 221 places so far, and confirming
  that each break makes a test fail.

What these tests cannot see:

- `SystemSerialDriver`, about 150 lines between the amp code and the real port. It needs a serial
  port, and the part that tells the amp's port from others needs Windows' registry.
- The real amp. The simulated one is built from what the plugin learnt about it.
- Windows itself: the tray icon, see-through windows, always-on-top, dragging, the registry entry
  for starting with Windows.

Those are tested by hand: every feature has been tested on a real PC with the Element IV connected.
