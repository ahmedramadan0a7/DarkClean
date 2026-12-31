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
