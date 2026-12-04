# EdgeLink

Custom cursor transitions between monitors on Windows 11 — independent of how the monitors are
arranged in the system settings.

A link joins a **span of one monitor's edge** with a **span of another's**. The spans may differ in
length and the cursor position is mapped proportionally, so a short span can lead onto the whole
edge of another screen. An edge can carry any number of links.

It also sets the brightness of every screen from one panel in the notification area: monitors
directly over DDC/CI, tablets through Home Assistant.

## Running

Download a build from [Releases](https://github.com/xelossan/EdgeLink/releases):

- `EdgeLink-setup-x64.exe` — installer: adds a Start menu shortcut and an uninstaller, installs
  for the current user without administrator rights. Needs the
  [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- `EdgeLink-win-x64.exe` — portable, a single file that needs nothing installed,
- `EdgeLink-win-x64-needs-dotnet10.exe` — portable, small, needs the .NET 10 Desktop Runtime.

Installing through winget from a self-hosted source is described in
[deploy/winget-source](deploy/winget-source/README.md).

Or build it yourself:

```powershell
dotnet publish src/EdgeLink -c Release -o publish
publish\EdgeLink.exe
```

The application lives in the notification area: a click on its icon opens the brightness panel,
a double-click the main window. Configuration: `%APPDATA%\EdgeLink\config.json`.

## Usage

- **New link:** grab a monitor edge on the schematic and drag it to an edge of another monitor.
- **Range:** drag the handles at the ends, or the whole span; exact pixel values go in the panel on the right.
- **Deleting:** `Delete`, or right-click the span.
- **Pause:** `Ctrl+Alt+Shift+E` or the tray icon menu. Changes apply immediately, so this shortcut
  is also the way out should the cursor get stuck.
- **Block edges outside links:** on a monitor that has at least one working link, the cursor can
  leave only through links. A monitor without links behaves as in plain Windows.
- **Physical sizes:** the schematic draws monitors at their real sizes (from EDID or, without it,
  estimated from Windows scaling). Tablets usually report their size wrongly or not at all, so you
  can click a monitor and enter its diagonal in inches (under "Recognition & size"). This affects
  the drawing only.
- **Settings:** starting with Windows and the Home Assistant connection.

## Brightness

Click a monitor and choose under "Brightness" how its brightness is set:

- **This monitor (DDC/CI)** — through the monitor itself, like its on-screen menu. Chosen
  automatically for ordinary monitors; if one does not answer, turn on DDC/CI in its menu.
- **Home Assistant: …** — for screens that cannot do it themselves, such as tablets. EdgeLink sets
  an `input_number` helper (its range is read from Home Assistant and shown as 0–100 %), and an
  automation of yours applies the value to the device. Enter the address and a long-lived access
  token in Settings; the token is stored encrypted for the current Windows user.

The panel opened by the tray icon has a slider for every connected screen. Monitors follow the
slider live. Home Assistant is sent only the value you settle on — when you let go of the slider,
or half a second after the last turn of the mouse wheel — because each change runs an automation
that typically notifies the device.

## Recognising monitors

Links are attached to a monitor profile in EdgeLink, not to a number or name from Windows.
Whenever the set of screens changes, profiles are matched again:

- ordinary monitors — by EDID serial number and model, and by port,
- virtual displays without EDID (spacedesk and the like) — by resolution, adapter and position,
  because their device path only reflects the order in which they were connected,
- virtual displays that share one made-up EDID among all their devices (Apollo for Moonlight
  clients) — by the serial number and name each device gets in it.

A disconnected monitor keeps its links — they wait for it to return. Under "Recognition & size" in
a monitor's panel: if two indistinguishable screens get mixed up, use "Swap with…"; if a known
screen comes back through another connection (a tablet through spacedesk instead of GlideX) and is
seen as new, use "This is: …" to merge it into the known one. "Identify monitors" shows the names
on the screens.

## Limitations

- Without administrator rights Windows does not deliver mouse movement while a window running as
  administrator is active. The fix: Settings → Start with Windows → "As administrator".
- Only physical mouse movement is controlled. Movement injected by software (remote desktop, touch
  on a tablet, automation) is passed through unchanged.
- When another program confines the cursor to its window (games), EdgeLink stays out of the way.

## Layout

- `src/EdgeLink.Core` — model, monitor matching and crossing logic; no Windows dependencies.
- `src/EdgeLink` — the WPF application, mouse hook, display enumeration, DDC/CI and Home Assistant.
- `tests/EdgeLink.Tests` — `dotnet test`.
