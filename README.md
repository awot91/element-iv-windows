# Element IV for Windows

A small Windows app for the JDS Labs Element IV: volume, mute, output, input, DAC filter, loudness,
crossfeed, LED, EQ profiles and modes, from a floating widget or from a panel at the tray. It talks
to the amp over its USB serial port, with code ported from the Stream Deck plugin.

<p><img src="docs/images/widget-pill.png" width="376" alt="The widget closed into a pill: the output, the volume, a bar to drag, mute, open and hide"></p>

<p><img src="docs/images/widget-card.png" width="376" alt="The widget opened into a card: headphones or speakers with the other one's level, the volume on a dial, minus, mute and plus, five modes with Music lit, and a block with the input, the EQ profile, loudness, crossfeed, the DAC filter and the LED"></p>

_The widget, closed and open, with five modes added. Music is lit: the amp is set the way that
mode sets it, and the small arrow says a second click goes back._

## Install

The [Releases](../../releases) page has two downloads:

- **`ElementIV-<version>-setup.exe`** installs the app for your Windows user, without
  administrator rights. It adds a Start menu entry and an entry under Settings → Apps to uninstall
  it from, and a newer version installs over the old one. Uninstalling keeps your settings and
  modes.
- **`ElementIV-<version>-win-x64.zip`** is the same app as a folder that runs from anywhere,
  without installing. Its `READ ME FIRST.txt` says how to start.

Windows may say "Windows protected your PC" the first time, because the app is new and not
signed: choose "More info", then "Run anyway".

## The two views

- **Floating widget.** A pill that stays on top of other windows and can be dragged anywhere: the
  output, the volume with a bar to drag, and mute. The arrow opens it into a card with the rest;
  the × hides it, and the app keeps running in the tray.
- **Panel.** A left click on the tray icon opens the same card as the widget's, at the tray. It
  closes when you click somewhere else, like the flyouts Windows has there. "Float" in its corner
  brings the widget back, or sends it away.

Both show the same amp, so they cannot disagree. On the card:

- The output switch shows the other output's level beside its name.
- The dial is dragged, or turned with the mouse wheel over it. − and + step a decibel.
- The arrows beside the EQ profile step through the profiles; a click on its name lists them.
  "Filter" lists the three DAC filters.
- The dot beside the name is filled while the app is talking to the amp ("Connected"), and a ring
  once it has let go of it ("Updated just now", "Updated 4 min ago").

A right click on the tray icon opens the menu, which is the only place the app can be quit from.
The app starts the way it was left.

## The amp

The app finds the Element IV by itself among the serial ports. Unless Sync display is on, it does
not hold the port: it opens it when you use a control, open the panel or point at the widget, and
gives it back two seconds after the last use. The Stream Deck plugin and JDS Labs Core can therefore have the amp
at other times; only one program can have it at any one moment, and the app says "In use by
another app" while that is somebody else. Meanwhile it shows how the amp was when it was last
read, greyed, and how long ago that was. It looks again by itself, and at once when you open the
panel or point at the widget.

Two things follow from not holding the port:

- What the views show is what the amp said the last time it was asked. The amp never announces a
  change, so a turn or a press of its knob or a change made in JDS Labs Core shows up when you
  next open the panel, point at the widget or use a control, not while they sit there.
- A button lights when the amp has confirmed the change, a moment after the click.

**Sync display** (in Settings, off at first) reads the amp every 2, 5 or 10 seconds while the
widget or the panel is on screen, so such changes show up by themselves. Meanwhile the app keeps
the port open between reads, so JDS Labs Core cannot connect. With the app in the tray only,
nothing is read and the port is given back as usual.

The first time it reaches the amp, and again after a firmware update, the app tests how this
firmware takes settings. That takes about two seconds and includes half a second of silence.

`ElementIV.exe --simulate` runs the app on an amp that exists only in memory, for trying it
without one.

## Modes

A mode is one button that sets several things at once: any of output, input, EQ profile, volume,
loudness, crossfeed and the LED. The app comes without modes. They are your own, and until you
have one the views and the tray menu have no place for them.

- **Adding one.** Settings (the sliders icon) has a Modes section. Pick a symbol, give the mode a
  title if you like, and choose what it sets. Everything starts on "Leave", so a mode changes only
  what you pick. "Use what the amp is set to" asks the amp how it is set right now and fills that
  in; the volume is left out.
- **Changing or removing one.** From its line in Settings, or with a right-click on it in the
  panel or the widget.
- **The order** of the row is set with the arrows in Settings. There can be ten modes.

A mode is lit while the amp is set the way the mode sets it. The volume does not count for that:
it stays lit while you turn it up or down. The one exception is a mode that sets nothing but a
volume: it is lit while the live output is at that volume. A mode without a title shows its
symbol alone.

**A second click on a lit mode goes back.** When you pick a mode, the app remembers how the amp
was set just before: output, input, EQ profile, loudness, crossfeed and the LED, as far as the
mode changes them. A click on the lit mode puts that back.

- Going from one mode to the next does not replace what is remembered. After Game, then Movies,
  then Music, a second click on Music goes straight back to the setup from before Game.
- A mode the amp was already set like has nothing to go back to. If the amp was in Game's setup
  and you pick Movies, a second click on Movies goes back to Game's setup.
- Changing something by hand that the last mode set (its input, say) ends that. The mode is no
  longer lit, and the next mode you pick remembers the setup it is picked from. The volume can be
  turned freely.
- The volume is not simply put back, because what is remembered can be many modes old. See
  "What keeps ears and speakers safe" below.
- A lit mode goes back only when there is nothing left for it to set. Two modes that differ only
  in their volume (Day at −25 dB, Night at −45 dB) are lit at the same time, because the volume
  does not count for that. With Day set, a click on Night turns the volume down, and a second
  click on Night goes back. A lit mode that goes back has a small arrow in its corner, and says
  so when you point at it.
- What is remembered is kept when the app is closed, and the amp is asked how it is set before
  the app decides, so a change made on the amp itself counts too.

## What keeps ears and speakers safe

- **A ceiling** per output (0 dB unless you change it). No control of the app goes above it.
- **Headphones come on quietly.** If they are louder than −40 dB when you switch to them, they are
  turned down first, before they go live, and the app says so under the level ("turned down from
  −28.0"; in the pill, in place of the bar for a few seconds).
- **Up is paced, down is at once.** Dragging the bar or the dial up follows at 10 dB a second and
  stops when you let go. The wheel and the + button never run more than 6 dB ahead of what you
  hear, however fast they are turned. While the level rises, the bright arc is what you hear and
  a dim one goes on to where it is heading ("rising to −22.0").
- **Mute keeps the level**, and unmuting brings it back.
- **Modes keep to the same rules.** A level in a mode stops at the ceiling of its output, in the
  editor and again when the mode is used, and a mode that switches to headphones turns them down
  first. Making or changing a mode changes nothing on the amp; using one does.
- **Going back never surprises with volume.** It leaves no output louder than it was before the
  modes, and it turns one up in two cases only. Headphones that come back come on at −40 dB or
  quieter and are then turned up again to where they were set. And if the mode you go back from
  had put its own volume in place of yours (Night at −45 dB), yours is brought back. Both in
  steps, and never above the ceiling. Otherwise the volume you are listening at stays where it
  is, and an output that is not the live one afterwards is only ever turned down. If an EQ
  profile to go back to has been deleted, the app says so, switches nothing, and keeps what it
  remembers.

## Build, test, run

It needs the .NET 10 SDK.

```
dotnet test                                                  # everything, on any OS
dotnet run --project src/ElementIV.App                       # the app
dotnet publish src/ElementIV.App -c Release -r win-x64 -o publish/ElementIV
```

The last line makes a folder that runs on a PC with nothing installed: `ElementIV.exe`, three
libraries it draws with, and the typeface's licence. About 40 MB on disk, 17 MB zipped.

The tests draw every view in every state into `artifacts/screens`, so a change to a view can be
looked at without starting the app.

CI does the rest on Windows, on every push: it makes the zip and the installer (Inno Setup 6,
`packaging/ElementIV.iss`), and `packaging/Test-Installer.ps1` installs, updates and uninstalls
the app to check the installer. A tag such as `v0.6.0` has to be the version in
`Directory.Build.props`; for one, CI attaches the zip and the installer to the release of that
name.

## Settings

`%LocalAppData%\ElementIV\settings.json` holds the limits, the modes, Sync display, where the
widget was left and what the app has to remember about the amp. The limits, the modes and Sync
display are set in the app (the sliders icon). The file can be changed by hand too, while the app is not running. This is what
modes look like in it:

```json
"modes": [
  { "name": "Game",  "symbol": "Game",  "input": "Optical", "output": "Speakers" },
  { "name": "Night", "symbol": "Night", "output": "Headphones", "volumeDb": -45, "loudness": "On", "led": "Off" }
]
```

A mode sets only what it names. `symbol` is one of `Game`, `Music`, `Pc`, `Movies`, `Night`,
`Tiles`; `loudness`, `crossfeed` and `led` are `On`, `Off` or left out; `profileId` is the EQ
profile's number on the amp.

`"port": "auto"` finds the amp by itself; `"port": "COM7"` names the port if that ever picks the
wrong one. `"syncSeconds"` is Sync display: 0 or left out is off, otherwise the seconds between
two reads, at least 2. The `amp` part is the app's own: the output offset to go back to after a mute, how
the LED was on before it was switched off, what the self-test found, and under `home` how the amp
was set before modes were picked.

Two logs are kept in the same folder. `amp.log` has a few lines per use: when the port was
opened and given back, what was changed, what went wrong. `crash.log` says what happened if the
app had to close because of a problem.

## Where things are

```
src/ElementIV.Core      no user interface: volume arithmetic, the amp as the app sees it (IAmp),
                        the Element IV behind it (Serial/), and the amp that exists only in memory
src/ElementIV.App       the app: one view model, two views of it, the tray icon, the settings file
tests/                  one project of tests for each
packaging/              the installer, its check, READ ME FIRST.txt for the zip, the icons' pictures
docs/DESIGN.md          why it is built the way it is
docs/images/            the pictures of the widget at the top of this page
```

The card the widget opens into and the panel are one view, `Views/AmpCard.axaml`. The dial and
the pill's bar are drawn by `Controls/Dial.cs` and `Controls/LevelSlider.cs`; the colours are in
`Styles/Theme.axaml`.

## How it was built

I used an AI coding assistant to help build this project.

## Licence

MIT, see [LICENSE](LICENSE).

This is an independent project, not affiliated with or endorsed by JDS Labs.

The app comes with the Barlow typeface (Barlow and Barlow Semi Condensed), © 2017 The Barlow
Project Authors, under the SIL Open Font License 1.1: `src/ElementIV.App/Assets/Fonts/OFL.txt`,
and `Barlow font licence.txt` beside the app.
