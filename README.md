# Forest Focus 🌿

A calm 20-20-20 eye-care timer and study stopwatch for Windows 11. Every display gets its own small, near-black,
Dynamic-Island-style pill; all of them are views of **one** shared timer.

## Run it

```
C:\Users\acrj1\Drei-Rice-Laptop\ForestFocus\dist\ForestFocus.exe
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
No accounts, network, or telemetry. "Launch at Windows sign-in" is off unless you turn it on (per-user Run key).

## Tests

- `obj\ForestFocus.Tests.exe` (built by `build.ps1`): 301 checks — timer transitions, pause accuracy, 100 accelerated
  cycles, sleep/lock/idle logic, stats crash-safety, audio shape, and SIMULATED multi-display layouts (mixed DPI,
  negative coordinates, connect/disconnect, mirrored outputs, HeyClicky placement, island detection).
- `tests\ui-test.ps1`: drives the real app on the REAL monitors with a throw-away profile (real mouse clicks inside
  the app's own windows; cursor restored).
