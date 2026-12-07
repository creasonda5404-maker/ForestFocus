# Forest Focus 🌿

A calm 20-20-20 eye-care timer and study stopwatch for Windows 11. Every display gets its own small, near-black,
Dynamic-Island-style pill; all of them are views of **one** shared timer.

## Run it

```
C:\Users\acrj1\src\ForestFocus\dist\ForestFocus.exe
```

Double-click the exe (no installer, no admin rights). Click any pill to open that display's dashboard, then
**Start studying**. Running it again just opens the dashboard; `ForestFocus.exe --exit` closes it gracefully.
The tray icon (sprout) has Show / Start-Pause / Eye break now / Skip / End session / Exit.

Rebuild from source: `powershell -ExecutionPolicy Bypass -File build.ps1 -RunTests` (uses the C# compiler that
ships with Windows' .NET Framework 4.8; nothing is downloaded).

## How it behaves

- **Cycle**: 20 min of active study → soft chime → every visible pill blooms into the eye-break card
  ("Look 20 feet away.", 20-second ring) → reward chime → "Beautiful work 🌿" → the next 20 minutes start on their own.
- **Two timers**: the eye-care countdown and a study stopwatch that counts up. Breaks are tracked separately.
- **Multi-display**: one pill per active display (mirrored outputs count as one). Pause/resume/breaks are
  instant on every pill; each sound plays once per event, never once per display. Dashboards open per display.
  Pills are added/removed automatically when monitors are connected, disconnected, re-arranged or re-scaled.
- **HeyClicky**: Forest Focus only *reads* where HeyClicky's notch window is and looks for its black island in a
  small screen strip. When found, the pill sits directly to its right (8-12 px gap, tops aligned) and is layered
  just beneath HeyClicky so HeyClicky is never covered. If the island can't be identified (e.g. a fullscreen app
  is in front or HeyClicky isn't showing it), the pill waits clear of HeyClicky's whole notch area and keeps
  re-checking. Nothing is injected, hooked, resized or changed in HeyClicky. Settings → *This display* →
  *Place beside HeyClicky* re-aligns manually; you can also drag a pill (position saved per display).
- **Focus**: pills never take keyboard focus (no-activate windows, verified with a 50 ms foreground watcher).
- **Fullscreen**: a fullscreen window hides only the pill on its display (other displays keep running breaks).
  Exclusive fullscreen games / presentation mode hide all pills and postpone the break until you're back.
  Windows quiet time mutes sounds. Toggle in Settings → *Quiet during fullscreen*.
- **Rendering**: software rendering only (no GPU device), no fullscreen or transparent overlay windows,
  ~0.1 % CPU while collapsed, nothing animates while idle.

## What counts as study time

- Counted: time in a running 20-minute interval.
- Not counted: paused time, eye breaks (stored separately), time while Windows sleeps (the monotonic clock
  excludes suspend), time while locked (auto-pause; resumes on unlock unless you choose "Stay paused"),
  and idle time if the optional idle-pause is on (it rewinds to your last input).
- Saved every 30 s and on every pause/break/exit as *deltas*, written atomically. A crash or power loss loses at
  most ~30 s and can never double-count. On launch the app starts idle (optionally auto-start in Settings).

Data stays on this PC: `%LOCALAPPDATA%\ForestFocus\` (`settings.json`, `stats.json`, `displays.txt` diagnostics).
The timer and the statistics never use the network, and there is no telemetry. The Music and Claude tabs added
later do go online, only for what they show (see below). "Launch at Windows sign-in" is off unless you turn it on
(per-user Run key).

## Music, Claude and Tools (added December 2026)

The dashboard has eight tabs: Focus, Today, **Calendar**, Progress, **Music**, **Duet**, **Tools**, Settings. The new ones
follow the look of the old ones and only work while they are on screen.

- **Music**: shows and controls whatever Windows says is playing (Spotify, a browser tab with YouTube Music, any
  player), with cover, seek bar and synced lyrics. Lyrics come from lrclib.net: only the song's title and artist are
  sent, nothing at all for ordinary browser videos, and Settings → MUSIC → *Look up lyrics online* turns it off.
  Found lyrics are kept in `lyrics\`.
- **Calendar** (its own tab since 5 December 2026, before that a view of Tools): the month with a dot on days that
  have events, the chosen day's events with "now" and "in 25 min" hints, and *Connect a calendar* for school or
  Google calendars. The Spotify light player and the queue were removed the same day; Music shows the lyrics.
- **Light around the screen / lyric line**: while a song plays, a thin light in the cover's colours sits at the
  screen edges and the sung line shows above the taskbar. Both are click-through, switch off in Settings → MUSIC,
  and are gone while a fullscreen app is up. The pulse follows how loud the PC's output is (a level meter; no sound
  is recorded).
- **Duet**: Claude (claude.ai) in a small page of its own inside the dashboard, using Microsoft's WebView2. Its
  sign-in and cookies live in `WebView2\`. Nothing of it runs until the tab is opened the first time, and it is
  closed again after ten minutes out of sight.
- **Tools**: *PC* (processor, memory, graphics card, network; Bluetooth, Wi-Fi and Dark mode switches, a VPN sign,
  and a power row: Lock, Sleep, Restart, Shut down. Sleep, Restart, Shut down and Bluetooth *off* need a second
  press within 3 s, and the power buttons do nothing while a game is open), *Mixer* (the volume of each program,
  the same numbers as Windows' own mixer; a program is only asked for its file name, never opened), *Clipboard*
  (the last texts you copied, kept in memory only and never written to disk; *Area*, *Screen*, *Colour* and *Text*
  grab the screen, a colour or the words in a part of it, with a small markup editor and saving to
  Pictures\Screenshots; and the *Shelf*: files dropped on the island are kept here as links, never moved) and
  *Notes* (`notes.txt`, with *Aa* text tools: case, sort and join lines, counts; one Ctrl+Z undoes them).
- **Desktop when tabbed out** (Settings → PC): games such as Forza Horizon leave a black full-screen layer when you
  tab out; Forest Focus makes it see-through until you go back (it can only do so when the game is not running as
  administrator).
- **Liquid open and close** (Settings → Look & feel, off by default): the island pours open and folds back like a
  drop of water instead of the usual spring.

## Tests

- `obj\ForestFocus.Tests.exe` (built by `build.ps1`): 10163 checks (5 December 2026) — timer transitions, pause accuracy, 100 accelerated
  cycles, sleep/lock/idle logic, stats crash-safety, audio shape, SIMULATED multi-display layouts (mixed DPI,
  negative coordinates, connect/disconnect, mirrored outputs, HeyClicky placement, island detection), and the logic
  behind the newer tabs (lyrics files, cover colours, the calendar list, screenshots, the shelf, the switches, what is sent to the lyrics site,
  program names in the mixer).
- `ForestFocus.exe --snapshot=DIR [--scenes=a,b,...]`: draws every tab far off the screen, saves a picture of each
  into DIR and exits. It uses its own settings folder (DIR\data), makes no sound and changes no volume. Build to
  another folder first (`build.ps1 -OutDir obj\stage`), because `dist` is in use while the app runs.
- `tests\ui-test.ps1`: drives the real app on the REAL monitors with a throw-away profile (real mouse clicks inside
  the app's own windows; cursor restored).
