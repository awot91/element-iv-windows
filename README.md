# Element IV for Windows

A small Windows app for the JDS Labs Element IV: volume, mute, output, input, DAC filter, loudness,
crossfeed, LED, EQ profiles and modes, from a floating widget or from a panel at the tray.

**Status: preview.** The app is complete on the outside and drives a simulated amp. Talking to
the real Element IV over its USB serial port is the next step; until then every view says
"Simulated amp".

## The two views

- **Panel.** A left click on the tray icon opens it, with everything at once. It closes when
  you click somewhere else, like the flyouts Windows has there.
- **Floating widget.** A pill that stays on top of other windows and can be dragged anywhere. The
  arrow opens it into a card with the rest; the × hides it, and the app keeps running in the tray.

Both show the same amp, so they cannot disagree. "Float" in the panel brings the widget back. A
right click on the tray icon opens the menu, which is the only place the app can be quit from. The
app starts the way it was left.

## What keeps ears and speakers safe

- **A ceiling** per output (0 dB unless you change it). No control of the app goes above it.
- **Headphones come on quietly.** If they are louder than −40 dB when you switch to them, they are
  turned down first, before they go live, and the app says so.
- **Up is paced, down is at once.** Dragging the bar or the ring up follows at 10 dB a second and
  stops when you let go. The wheel and the + button never run more than 6 dB ahead of what you
  hear, however fast they are turned.
- **Mute keeps the level**, and unmuting brings it back.

## Build, test, run

It needs the .NET 10 SDK.

```
dotnet test                                                  # everything, on any OS
dotnet run --project src/ElementIV.App                       # the app
dotnet publish src/ElementIV.App -c Release -r win-x64 -o publish/ElementIV
```

The last line makes a folder that runs on a PC with nothing installed: `ElementIV.exe` and three
libraries it draws with. About 37 MB on disk, 15 MB zipped.

The tests draw every view in every state into `artifacts/screens`, so a change to a view can be
looked at without starting the app.

## Settings

`%LocalAppData%\ElementIV\settings.json` holds the limits, the modes and where the widget was left.
The limits are set in the app (the sliders icon). Modes have no editor yet and are set in the file:

```json
"modes": [
  { "name": "Game",  "symbol": "Game",  "input": "Optical", "output": "Speakers" },
  { "name": "Night", "symbol": "Night", "output": "Headphones", "volumeDb": -45, "loudness": "On", "led": "Off" }
]
```

A mode sets only what it names. `symbol` is one of `Game`, `Music`, `Pc`, `Movies`, `Night`,
`Tiles`; `loudness`, `crossfeed` and `led` are `On`, `Off` or left out; `profileId` is the EQ
profile's number on the amp. If the app has to close because of a problem, `crash.log` in the
same folder says what happened.

## Where things are

```
src/ElementIV.Core      no user interface: volume arithmetic, the amp as the app sees it (IAmp),
                        and the simulated amp
src/ElementIV.App       the app: one view model, two views of it, the tray icon, the settings file
tests/                  one project of tests for each
docs/DESIGN.md          why it is built the way it is
```
