# DarkClean 1.0.2

Nine fixes and two new features from the first round of feedback.

## What's new in 1.0.2

- **Live gauges.** The CPU, RAM and GPU rings refresh once a second instead of every five, the GPU no longer waits twenty seconds for its turn, and every sample runs on a worker thread so the window no longer stalls while the counters are read.
- **The CPU number matches Task Manager.** The figure now comes from the same Windows counter Task Manager reads, Processor Information(_Total) % Processor Utility, which weighs processor time by the frequency the cores actually run at, so turbo and throttling no longer make the two disagree.
- **Stronger memory optimization.** Free Up RAM now runs the whole pass a dedicated memory optimizer runs: trim the eligible working sets, purge the Windows standby list, trim the system file cache, then report what Windows itself shows before and after. Without administrator rights Windows refuses the two biggest steps, so DarkClean now says so and offers the elevated restart once.
- **Automatic RAM optimization.** A new Settings section switches automatic optimization on and sets the threshold (default 80%). DarkClean runs the same pass by itself when usage stays above it, waits ten minutes between runs, re-arms only after usage falls five points below the threshold, stays away from a full-screen game or video and from Game Mode, and logs every automatic run to logs\auto-optimize.log.
- **The tray numbers bring the window forward.** Clicking a CPU, RAM or GPU icon now hands the foreground to DarkClean instead of leaving the restored window behind the active one.
- **The shortcut works from the tray.** Ctrl+Alt+A is registered on a window that belongs to the application rather than to the main window, so it keeps working with DarkClean hidden in the notification area. A combination another program already owns (error 1409) is retried for a minute instead of staying dead until the settings are saved again.
- **Game Mode finds more games.** Games installed in Steam, Epic, GOG, Riot, Ubisoft, EA, Battle.net and Xbox library folders are listed even when they have no visible window, and a game running elevated is no longer dropped just because DarkClean cannot read it again.
- **Add a game by hand.** Game Mode has an Add game... button for titles installed outside those folders. The choice is remembered and appears in the list like a detected game; a game that is not running, or whose file was moved, stays listed as not running so it can be removed instead of vanishing.
- **Updates page fixed.** The download progress bar asked to write back to a read-only value, which threw an interface error as soon as the page opened. It is bound one way now, and the same mistake was removed from the dashboard and disk analyser bars.
- **About panel.** The DarkClean logo renders again, and a new A7 Studio accounts block sits under the personal accounts.

# DarkClean 1.0.1

DarkClean is now published by A7 Studio, and the update downloads inside the app.

## What's new in 1.0.1

- Publisher, company and copyright metadata are now A7 Studio, in the exe and in the installer.
- The About page credits A7 Studio in both languages.
- Added a copyright notice and a proprietary `LICENSE`.
- The Download update button now fetches the package inside DarkClean: a progress bar shows the download, the file lands in your Downloads folder, and no browser opens.
- No feature changes: same tools, same behaviour as 1.0.0.

## What it does

- **System cleaner.** Temporary files, browser cache, Windows delivery optimisation, prefetch, system logs and error reports, with the size shown before anything is removed. Windows folders, installed programs and locked files are protected, and every failure is reported with its reason.
- **Memory optimiser.** Choose which background apps give their memory back. DarkClean trims the working set and drops the standby list, then shows the result before and after.
- **Dashboard and tray monitor.** Live CPU, RAM and GPU next to the clock as one tray icon, plus Ctrl+Alt+M to free RAM from anywhere.
- **Game mode.** Raises the game's priority, switches to the High Performance plan and lowers the apps you pick, then restores everything when the game exits.
- **Running processes.** CPU, RAM, publisher, disk read/write and a warning beside the system processes you should not end.
- **Network and privacy.** Per-app download and upload rates with Windows SRUM history, and a log of which apps used the camera, the microphone and your location.
- **Startup, background apps and services.** Everything Windows starts, everything allowed to run in the background, and the services you can switch off, each with a plain explanation.
- **Disk analyser.** The largest folders, files and file types on the drive, and a path inspector before a permanent delete.
- **Updates page.** Release history plus a manifest check against version.json.
- **Arabic and English, light and dark.** The interface follows the Windows theme instantly, including the title bar.

## Install

- DarkClean-Setup-1.0.1.exe installs for the current user in %LocalAppData%\Programs\DarkClean. No administrator rights needed.
- Or unzip DarkClean-1.0.1-win-x64.zip and run DarkClean.exe. The build is self-contained, so the .NET runtime is not required.

## Requirements

Windows 10 or 11, x64. Per-app network rates (ETW), the SRUM history and switching Windows services need administrator rights; DarkClean asks once before elevating.

## Known notes

The installer and the exe are not code-signed, so Windows SmartScreen shows "Windows protected your PC" on first run. Choose More info, then Run anyway.

Copyright (c) 2026 A7 Studio. Released under the MIT License.
