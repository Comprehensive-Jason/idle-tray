<img src="logo/logo.svg" width="96" alt="A green memory chip, asleep">

# Idle Tray

One tray icon for Windows 11 that stops four desktop apps from holding RAM (and, for two of them, using CPU) while you aren't looking at them. Each can be switched on or off by itself.

| App | What it does | When |
|---|---|---|
| Superwhisper | Pauses its page and trims its RAM | 10 seconds after a push-to-talk dictation finishes |
| ClickUp | Trims its RAM, never pauses it | 10 seconds after it leaves the screen, then at most every 2 minutes |
| Todoist | Trims its RAM, never pauses it | Same as ClickUp |
| Google Drive | Pauses its window and trims its RAM; syncing carries on | After 30 seconds hidden |

> Unofficial, and not affiliated with any of these companies. The proper fixes belong in the apps themselves.

## Use

- **Left-click the tray icon** for the panel: a switch and a live status for each app, and a menu for whose status the tray icon shows (Superwhisper's at first).
- **Right-click** to pause Superwhisper now, to start Idle Tray at sign-in, to open the log, or to exit. Exiting wakes everything.
- **Icon colors:** green = awake, amber = waiting, blue with pause bars = paused or trimmed, gray = off or not running, red = a problem (point at the icon to read it).
- Running `IdleTray.exe` again opens the panel; `IdleTray.exe --quit` exits.

If one of the apps misbehaves, turn off its switch first. That undoes everything within 2 seconds.

## What "off the screen" means

ClickUp and Todoist count as off the screen when no window of theirs can be seen: closed to the tray, minimized, on another virtual desktop, or completely covered by other windows. The window you are working in always counts as on screen, and see-through overlays don't count as cover.

A trim also needs the app to hold more than 150 MB, use less than 10% of one CPU core, and not be using the microphone.

## What trimming does and doesn't do

- **It moves idle memory out of RAM; it doesn't make the app use less memory overall.** "Commit size" in Task Manager stays the same. Only quitting the app frees that.
- **The app's figure drops more than your free RAM rises,** because Windows keeps part of what was trimmed in RAM in compressed form. In one measurement Todoist fell from 541 MB to 26 MB, while available RAM rose by about 375 MB.
- **It grows back,** so the check repeats. That Todoist was at 45 MB after 2 minutes and 66 MB after 8.
- **With plenty of free RAM you don't need this.** Windows does the same by itself once RAM runs low, just later.

## Build

There is no download. Build it with the C# compiler that ships with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Then run `dist\IdleTray.exe`. It needs no administrator rights and makes no network connections. Settings are in `HKCU\Software\IdleTray`, and the log is `%LOCALAPPDATA%\IdleTray\activity.log`.

`dist\Checks.exe` runs the tests. `--windows` tests the on-screen detection with real windows for 6 seconds, `--status` prints one reading of ClickUp and Todoist, and `--shot file.png` draws the panel to a picture.

## How it stays safe

- Pausing uses a Windows state handle, so Windows wakes the apps by itself if Idle Tray crashes or is ended in Task Manager.
- Superwhisper wakes when its shortcut goes down, before it handles the key. It stays awake while it has the focus, uses the microphone, or hasn't clearly finished a dictation. The keyboard hook only looks for Superwhisper's own shortcuts and is removed while its switch is off.
- Google Drive wakes when one of its windows appears or the hidden-icons flyout opens. If Drive opens a window by itself, it can hang for 6 to 9 seconds before Idle Tray notices and wakes it.
- Each app has its own thread, so a slow check of one never delays waking another.
- It won't manage an app while the older separate WhisperIdle, DriveIdle, or ClickUpIdle is running.

Pausing relies on undocumented Windows calls (`NtCreateProcessStateChange` and `NtChangeProcessState`) and on Superwhisper 1.8's local files, so an update to either can break it.

## Code

- `Program.cs`: tray icon, menu, start and stop
- `Panel.cs`, `Icons.cs`: the panel and the pictures
- `Module.cs`: what every module shares (its thread, status, settings, log, process list)
- `TrimModule.cs`: trimming an app that is off screen, with the rule and its limits at the top; `ScreenView.cs` decides what is on screen
- `Apps/`: one entry per app
  - `ClickUp.cs`, `Todoist.cs`: a few lines each, using `TrimModule`
  - `GoogleDrive.cs`: finding, pausing, and waking its window
  - `Superwhisper/`: `WhisperModule.cs`, with `Target.cs` (finding and pausing it), `Cycle.cs` (when a dictation is finished), and `Hotkeys.cs` (its shortcuts)
- `Checks.cs`: tests
- `logo/make.py`: draws the logo and the icon

## Adding an app

Try trimming first: copy `Apps/Todoist.cs`, change the names and the exe, give it its own mutex name, and add it to the list in `Program.cs`. It suits apps that are slow to quit and reopen but do little while hidden.

Pausing saves CPU as well, but a paused app can't notify you, answer a shortcut, or sync, and may hang when something opens its window. It needs its own module that knows exactly when to wake the app.
