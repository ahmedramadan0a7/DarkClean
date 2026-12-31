# DarkClean

A free, open-source Windows cleaner, RAM optimizer and system monitor. One window, no account, no ads, no cloud.

- **Clean safely**: temporary files, browser cache, prefetch and logs, with the size shown before anything is deleted.
- **Free the RAM you choose**: pick which background apps give memory back, and see the before and after.
- **Watch the machine**: live CPU, RAM and GPU in the tray, plus `Ctrl+Alt+M` to free RAM from anywhere.
- **Windows 10 and 11 · Arabic and English · MIT licence**

<p align="center">
  <a href="https://github.com/ahmedramadan0a7/DarkClean/releases/latest"><b>⬇ Download the latest release</b></a> · <code>DarkClean-Setup-1.0.1.exe</code> · 69 MB · Windows 10/11 x64 · no admin rights<br>
  Free and open source. <a href="https://github.com/ahmedramadan0a7/DarkClean"><b>Star the repo ⭐</b></a> if it saves you time.
</p>

<p align="center"><img src="docs/readme/hero.png" alt="DarkClean: CPU, RAM, GPU and network in one window"></p>

## What it does

**Clean safely.** Temporary files, browser cache, delivery optimisation, prefetch, system logs and error reports. The size is shown before anything is deleted, and Windows folders, installed programs and locked files are protected. Every failure is reported with its reason.

**Free the memory you choose.** Pick which background apps give their memory back. DarkClean trims the working set and drops the standby list, then shows the result before and after. Nothing is closed without asking.

**See what the machine is doing.** Live CPU, RAM and GPU next to the clock, as one combined tray icon, plus a global `Ctrl+Alt+M` shortcut that frees RAM from anywhere.

**Game Mode.** Raises the selected game's priority, switches to the High Performance plan and lowers the priority of the apps you pick. Every change is restored when the game exits, when you press Stop, or when DarkClean closes.

**Network and privacy.** Per-application network rates with Windows SRUM history, and a log of which apps used the camera, the microphone and your location.

**Startup, background apps and services.** Everything Windows starts, everything allowed to run in the background, and the services you can switch off, each with a plain explanation.

**Disk analysis and file removal.** The largest folders, files and file types on the drive, and a path inspector before a permanent delete.

**Arabic and English, light and dark.** The interface follows the Windows theme instantly, including the title bar.

## Screenshots

<p align="center"><img src="docs/readme/shot-dashboard.png" alt="Dashboard"></p>
<p align="center"><em>Dashboard: CPU, RAM, GPU and the network at a glance, with the cleanable space and the last cleanup.</em></p>

<p align="center"><img src="docs/readme/shot-cleaner.png" alt="System cleaner"></p>
<p align="center"><em>System cleaner: Scan first, review the file counts and sizes, then clean only what you confirmed.</em></p>

<p align="center"><img src="docs/readme/shot-memory.png" alt="Memory optimizer"></p>
<p align="center"><em>Memory optimizer: What Free Up RAM actually does, and the eligible apps you choose from.</em></p>

<p align="center"><img src="docs/readme/shot-processes.png" alt="Running processes"></p>
<p align="center"><em>Running processes: Every process with CPU, RAM, publisher and disk read/write, and a warning beside the system processes you should not end.</em></p>

<p align="center"><img src="docs/readme/shot-gamemode.png" alt="Game mode"></p>
<p align="center"><em>Game mode: Raise the game's priority, switch to the High Performance plan and lower the apps you pick, restored when the game exits.</em></p>

<p align="center"><img src="docs/readme/shot-network.png" alt="Network monitor"></p>
<p align="center"><em>Network monitor: Per-app download and upload rates, the Windows data-use history, and the apps that used the camera, microphone and location.</em></p>

## Running it

1. **Install it:** run `DarkClean-Setup-<version>.exe`. It installs for the current user in `%LocalAppData%\Programs\DarkClean`, with no administrator rights needed.
2. **Or use the portable exe:** `DarkClean.exe` on its own, nothing to install.
3. **Or unzip** `DarkClean-<version>-win-x64.zip` and run the exe inside.

The build is self-contained, so the .NET runtime does not have to be installed.

## Before you run it

- Windows 10 or 11, x64.
- Some features need administrator rights: per-app network rates (ETW), the SRUM history, and switching Windows services. DarkClean asks once before elevating; everything else works without it.
- The installer and the exe are not code-signed, so Windows SmartScreen shows "Windows protected your PC" the first time. Choose **More info** then **Run anyway**.

## Build from source

```powershell
dotnet restore
dotnet build -c Release
dotnet run
```

Single-file exe and installer:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-win-x64.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1
```

The first writes `artifacts\win-x64\DarkClean.exe` and `artifacts\DarkClean-<version>-win-x64.zip`. The second also compiles `installer\DarkClean.iss` with Inno Setup 6 (https://jrsoftware.org/isdl.php) into `artifacts\DarkClean-Setup-<version>.exe`. Trimming is not used: WPF loads types by reflection and a trimmed build fails at runtime.

## Repository layout

```
DarkClean.csproj        project file (version lives here)
App.xaml / MainWindow   application shell and sidebar navigation
Views/                  one XAML view per page
ViewModels/             page logic and bindings
Models/                 plain data types, including the release history (ChangelogCatalog.cs)
Services/               Windows and system access (cleanup, memory, network, theme, updates)
Helpers/                localization, commands, converters
Resources/              DarkTheme.xaml and LightTheme.xaml
Assets/                 application icon (png + ico)
docs/readme/            images used by this README
scripts/                build-debug.ps1, publish-win-x64.ps1, build-installer.ps1
installer/              Inno Setup script
version.json            update manifest read by the Updates page
.github/workflows/      build: publishes the exe and installer, attaches both to a v* tag release
```

## Updates

The Updates page shows the release history and checks `version.json` for a newer build. The manifest is a small JSON file:

```json
{
  "version": "1.0.1",
  "download_url": "https://github.com/ahmedramadan0a7/DarkClean/releases/download/v1.0.1/DarkClean-1.0.1-win-x64.zip",
  "notes": ["first change", "second change"]
}
```

- The manifest URL is `UpdateService.DefaultManifestUrl` in `Services/UpdateService.cs`, and can be overridden per user in `settings.json` with `UpdateManifestUrl`.
- DarkClean checks once when it opens. When the manifest version is newer than the running build, the Updates entry in the sidebar shows a green dot, the page names the available version, and **Download update** opens `download_url`.
- When the manifest cannot be reached the page says so and the rest of the app keeps working. Nothing is downloaded or installed automatically.
- Add an entry to `Models/ChangelogCatalog.cs` when a version ships; the entry matching the running build is badged automatically.

## Continuous build

`.github/workflows/build.yml` runs on every push to `main` and on `v*` tags. It publishes the exe, builds the installer, uploads both as a build artifact, and on a `v*` tag attaches them to the GitHub release.

## License

DarkClean is free and open source under the [MIT License](LICENSE). Copyright (c) 2026 A7 Studio.

You can use, modify and redistribute the code, including in commercial work, as long as the copyright notice and the licence text stay with it. The software comes with no warranty. The DarkClean name and logo are A7 Studio's product identity, which the MIT licence does not grant.

<p align="center"><sub>DarkClean is a product of A7 Studio.</sub></p>
