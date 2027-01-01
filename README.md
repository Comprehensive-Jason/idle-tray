<img src="logo/logo.svg" width="96" alt="A green memory chip, asleep">

# Idle Tray

One tray icon for Windows 11 that stops desktop apps from holding RAM (and, for two of them, using CPU) while you aren't looking at them. It knows four apps already, you can add others, and each can be switched on or off by itself.

| App | What it does | When |
|---|---|---|
| Superwhisper | Pauses its page and trims its RAM | 10 seconds after a push-to-talk dictation finishes, or after 30 idle seconds following a lock, an unlock, or a resume (1.5 minutes after Idle Tray starts, 2.5 after Superwhisper does). Every 5 minutes the page runs for 10 seconds, to take Superwhisper's list of apps |
| ClickUp | Trims its RAM, never pauses it | 10 seconds after it leaves the screen, then at most every 2 minutes |
| Todoist | Trims its RAM, never pauses it | Same as ClickUp |
| Google Drive | Pauses its window and trims its RAM; syncing carries on | After 30 seconds hidden |
| Apps you add | Trims their RAM, never pauses them | Same as ClickUp |

> Unofficial, and not affiliated with any of these companies. The proper fixes belong in the apps themselves.

## Install

Download `IdleTray-...-setup.exe` from the [latest release](https://github.com/Comprehensive-Jason/idle-tray/releases/latest) and run it. It installs for your user only, without administrator rights. The installer isn't signed, so Windows may warn about it.

**To install and update with [UniGetUI](https://github.com/Devolutions/UniGetUI)** instead, add this repository as a source once. In PowerShell as administrator:

```powershell
irm https://raw.githubusercontent.com/Comprehensive-Jason/idle-tray/main/packaging/setup-unigetui.ps1 | iex
```

Restart UniGetUI and look for "Idle Tray". [The script](packaging/setup-unigetui.ps1) adds one entry to UniGetUI's software catalog and lets that source offer unsigned installers; UniGetUI still checks each download against the release's SHA-256.

An update closes Idle Tray (which wakes every app), then starts it again. Uninstalling keeps your settings and the log.

## Use

- **Left-click the tray icon** for the panel: a switch and a live status for each app. Click an app's row to show its status in the tray icon (Superwhisper's at first), or the top row for Idle Tray's own logo, with the total saving when you point at it.
- **Add an app** in the panel lists your running programs that have a window and more than 150 MB of memory, with the ones using the most RAM first. Pick one to trim it like ClickUp. Added apps are listed alphabetically below the built-in ones; right-click one to remove it. A long list scrolls.
- **Right-click** to pause Superwhisper now, to start Idle Tray at sign-in, to open the log, or to exit. Exiting wakes everything.
- **Icon colors:** green = awake, amber = waiting, blue with pause bars = paused or trimmed, gray = off or not running, red = a problem (point at the icon to read it). Idle Tray's own logo stays plain, and gets a red dot if any app has a problem. An app that hasn't been seen running yet shows that logo with its own dot.
- Running `IdleTray.exe` again opens the panel; `IdleTray.exe --quit` exits.

If one of the apps misbehaves, turn off its switch first. That undoes everything within 2 seconds.

## What "off the screen" means

ClickUp and Todoist count as off the screen when no window of theirs can be seen: closed to the tray, minimized, on another virtual desktop, or completely covered by other windows. The window you are working in always counts as on screen, and see-through overlays don't count as cover.

A trim also needs the app to hold more than 150 MB, use less than 10% of one CPU core, and not be playing or recording sound.

Some programs are never trimmed or offered: security software, anti-cheat, games and their launchers, mouse and keyboard tools, Windows itself, and anything running as administrator.

**Some apps can't be trimmed.** A program can lock its memory in RAM so that it opens instantly, and Windows then keeps it there whoever asks. Raycast does this. Idle Tray doesn't offer such apps, and says so if one is already in the list.

**Apps that read their memory straight back are trimmed less often.** If less than a third of an app stays out of RAM on average, the 2 minutes double each time, up to 16. They start again at 2 once you've had the app on screen.

**Not everything is worth adding.** An app you open many times an hour spends time reading its memory back. A browser is better served by its own setting for unloading tabs.

## What trimming does and doesn't do

- **It moves idle memory out of RAM; it doesn't make the app use less memory overall.** "Commit size" in Task Manager stays the same. Only quitting the app frees that.
- **The app's figure drops more than your free RAM rises,** because Windows keeps part of what was trimmed in RAM in compressed form. In one measurement Todoist fell from 541 MB to 26 MB, while available RAM rose by about 375 MB.
- **"Saving about…" in the panel subtracts that compressed part.** It is an estimate: what the apps would hold if left alone, minus what they hold now, minus the share Windows was seen to keep compressed after recent trims.
- **It grows back,** so the check repeats. That Todoist was at 45 MB after 2 minutes and 66 MB after 8.
- **With plenty of free RAM you don't need this.** Windows does the same by itself once RAM runs low, just later.

## Build

It needs only the C# compiler that ships with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Then run `dist\IdleTray.exe`. It needs no administrator rights and makes no network connections. Settings are in `HKCU\Software\IdleTray`, and the log is `%LOCALAPPDATA%\IdleTray\activity.log`.

`dist\Checks.exe` runs the tests. `--windows` tests the on-screen detection with real windows for 6 seconds, `--status` prints one reading of ClickUp and Todoist, `--found` prints what "Add an app" would offer and what is playing sound, `--recording` prints which programs use the microphone for a minute, and `--shot file.png` draws the panel to a picture.

## How it stays safe

- Pausing uses a Windows state handle, so Windows wakes the apps by itself if Idle Tray crashes or is ended in Task Manager.
- Superwhisper wakes when its shortcut goes down, before it handles the key. It stays awake while it has the focus, records, or hasn't clearly finished a dictation. The log says why it was paused or woken each time. The keyboard hook only looks for Superwhisper's own shortcuts and is removed while its switch is off.
- A paused Superwhisper page is woken about 5 seconds before Superwhisper sends it the list of installed apps, icons included, and paused again a few seconds after. That happens every 5 minutes. A list that reaches a paused page stays in memory (8 GB in 17 hours, seen with 1.8.2), and some of it stays even after the page is woken. The time of the next list comes from the file Superwhisper saves it to, `activation_cache.json` (only the file's date is read), and after a start also from when Superwhisper started, because the second list comes early. If the list stops coming on time, the page is woken every 15 minutes instead.
- Google Drive wakes when one of its windows appears or the hidden-icons flyout opens. If Drive opens a window by itself, it can hang for 6 to 9 seconds before Idle Tray notices and wakes it.
- Each app has its own thread, so a slow check of one never delays waking another.
- It won't manage an app while the older separate WhisperIdle, DriveIdle, or ClickUpIdle is running.

Pausing relies on undocumented Windows calls (`NtCreateProcessStateChange` and `NtChangeProcessState`) and on Superwhisper 1.8's local files, so an update to either can break it.

## Code

- `Program.cs`: tray icon, menu, start and stop
- `Panel.cs`, `Icons.cs`: the panel and the pictures
- `Module.cs`: what every module shares (its thread, status, settings, log, process list)
- `Memory.cs`: measuring apps, and the saving; `Audio.cs`: which apps are playing sound; `NeverTouch.cs`: the programs left alone
- `TrimModule.cs`: trimming an app that is off screen, with the rule and its limits at the top; `ScreenView.cs` decides what is on screen
- `Apps/`: one entry per app
  - `ClickUp.cs`, `Todoist.cs`: a few lines each, using `TrimModule`
  - `AddedApp.cs`: the apps added in the panel, and finding the ones to offer
  - `GoogleDrive.cs`: finding, pausing, and waking its window
  - `Superwhisper/`: `WhisperModule.cs`, with `Target.cs` (finding and pausing it), `Cycle.cs` (when a dictation is finished), and `Hotkeys.cs` (its shortcuts)
- `Checks.cs`: tests
- `packaging/`: the installer, the files of a release, and a test that installs, updates, and uninstalls it with UniGetUI. To release, change `VERSION`, commit, and push a matching tag such as `v1.0.0`
- `logo/make.py`: draws the logo and the icon

## Adding an app in code

Use **Add an app** in the panel for trimming; no code is needed.

Pausing saves CPU as well, but a paused app can't notify you, answer a shortcut, or sync, and may hang when something opens its window. It needs its own module that knows exactly when to wake the app.

## Thanks

The sound check, much of the never-touch list, and the way savings are estimated come from [RamPilot](https://github.com/ilkerprdal/RamPilot), which lowers memory gradually instead. See `THIRD-PARTY-NOTICES.md`.
