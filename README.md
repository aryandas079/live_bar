<div align="center">

<img src="docs/screenshots/app-icon.png" width="96" alt="LiveBar Logo">

# LiveBar

### Dynamic Desktop for Windows 11

**Your desktop. More alive.**

A modern, open-source, Dynamic Island-inspired desktop companion for Windows.

Music, calls, notifications, timers and system activity — all within reach.

<p>
  <a href="https://github.com/aryandas079/live_bar/releases/latest"><img src="https://img.shields.io/github/v/release/aryandas079/live_bar?style=flat&color=2ea44f" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache%202.0-0078D4?style=flat" alt="License"></a>
  <img src="https://img.shields.io/badge/Windows-11-0078D4?style=flat" alt="Windows 11">
  <img src="https://img.shields.io/badge/C%23-14-512BD4?style=flat" alt="C# 14">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat" alt=".NET 10">
  <img src="https://img.shields.io/badge/UI-WPF%20%2B%20WinUI%203-2ea44f?style=flat" alt="WPF + WinUI 3">
</p>

<p>
  <a href="https://github.com/aryandas079/live_bar/releases"><img src="https://img.shields.io/github/downloads/aryandas079/live_bar/total?style=flat&color=0078D4" alt="Downloads"></a>
  <a href="https://github.com/aryandas079/live_bar/stargazers"><img src="https://img.shields.io/github/stars/aryandas079/live_bar?style=flat&logo=github&color=EAC54F" alt="Stars"></a>
  <a href="https://github.com/aryandas079/live_bar/issues"><img src="https://img.shields.io/github/issues/aryandas079/live_bar?style=flat&color=2ea44f" alt="Issues"></a>
  <a href="https://github.com/aryandas079/live_bar/commits/main"><img src="https://img.shields.io/github/last-commit/aryandas079/live_bar?style=flat&color=2ea44f" alt="Last Commit"></a>
</p>

<p>
  <a href="https://github.com/aryandas079/live_bar/releases/latest"><img src="https://img.shields.io/badge/Download%20LiveBar-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Download LiveBar"></a>
</p>

<p>
  <a href="#features">Features</a>
  &nbsp;·&nbsp;
  <a href="#get-started">Installation</a>
  &nbsp;·&nbsp;
  <a href="#screenshots">Screenshots</a>
  &nbsp;·&nbsp;
  <a href="#customization">Customization</a>
  &nbsp;·&nbsp;
  <a href="#development">Development</a>
  &nbsp;·&nbsp;
  <a href="#community">Community</a>
</p>

<img src="docs/assets/showcase-activities.png" width="960" alt="LiveBar presentation overview showing music with lyrics, clock and weather, timer controls, an incoming call and an alarm">

</div>

--- 

## Overview

LiveBar puts a small, animated notch at the top of your desktop. Hover to open the current activity, control playback, check a timer or respond to a call. Drop files onto the notch to keep them on the shelf or open the Windows share sheet.

LiveBar brings important desktop activities together in a compact, animated notch at the top of your screen. Instead of switching between applications to check playback, monitor system activity or manage a timer, you can access these controls directly from the notch.

Hover over the notch to reveal activity cards, control music or interact with an incoming call. Drop files onto the shelf to keep them within reach, drag them back out or share them using the Windows share sheet.

LiveBar combines a WPF overlay with a WinUI 3 Customizer, offering configurable appearance and individual activity modules.

## Features

| Media and productivity | System and connectivity |
| :--- | :--- |
| Music playback, artwork and synchronized lyrics | CPU, GPU and RAM monitoring |
| Incoming calls and Windows Clock alarms | Network speed, ping and Explorer file-transfer progress |
| Clock, weather, timers, Pomodoro and stopwatch | Bluetooth, Wi-Fi and hotspot indicators |
| Clipboard history and drag-and-drop file shelf | Charging, volume, brightness and power status |
| Calendar reminders and recent notifications | Camera, microphone and recording indicators |

### Music and synchronized lyrics

View track artwork, playback controls, track progress and lyrics in a single card. Lyrics matching uses the artist, track title and duration to help reduce incorrect matches.

Browser-based music from Spotify, YouTube Music, Apple Music, SoundCloud, Deezer and Tidal can appear when the media session or window identifies the content as music. Videos, Shorts and Reels are excluded from the music card by its detection logic.

### Calls and alarms

Incoming calls can display the caller, source application and available call controls. Active calls show an in-call indicator, animated bars and a hang-up control where supported.

When a Windows Clock alarm rings, LiveBar displays an amber activity card with Snooze and Stop actions using the Clock application's controls.

<details>
<summary><b>Supported call sources</b></summary>

Call detection can read supported windows from WhatsApp, Phone Link, Teams, Zoom, Telegram, Signal, Skype, Webex and Discord. Messenger, Instagram and other social calls relayed through Phone Link may be detected through notifications.

Detection and available actions depend on the application, its version and the information it exposes to Windows.

</details>

### Clock, weather and focus

Access the time, date, weather, clipboard and shelf shortcuts from the clock card. Set timers, start a Pomodoro session with 25 minutes of focus followed by a 5-minute break, or use the stopwatch.

### System monitoring and live activity

<p align="center">
  <img src="docs/assets/showcase-status.png" width="640" alt="Presentation overview of LiveBar system monitor, network activity and file-transfer progress cards">
</p>

| Activity | Details |
| :--- | :--- |
| **System monitor** | CPU, GPU and RAM usage through the notch's dropdown. |
| **Network** | Ping, download and upload speed on a dedicated page. |
| **File transfers** | Progress, remaining files, speed and estimated time from Windows Explorer copy dialogs. |
| **Bluetooth** | Device name, type and battery level when reported by Windows. |
| **Wi-Fi and hotspot** | Animated Wi-Fi glyph and hotspot indicator. |
| **Battery and system** | Charging, volume, brightness, power mode, Focus Assist and Night Light activity. |
| **Privacy and lock state** | Camera, microphone and recording activity, plus lock and unlock animations. |
| **Calendar and notifications** | Upcoming calendar reminders and recent Windows notifications. |

### Clipboard and file shelf

Keep recent copied text available with individual Copy and Remove actions. Drop files onto the notch or its shelf card to view file icons and image previews. Drag files back out, select Share to open the Windows share sheet, or right-click an item to remove it from the shelf.

## Get started

### System requirements

| Component | Requirement |
| :--- | :--- |
| Operating system | Windows 11; the source project targets build 22621 (22H2) or later. |
| Release architecture | x64 for the currently published MSIX package. |
| Build from source | .NET 10 SDK with Windows Desktop components. |
| Framework-dependent builds | .NET 10 Windows Desktop Runtime. |

### Download and install

1. Open the [latest GitHub release](https://github.com/aryandas079/live_bar/releases/latest).
2. Download the x64 `.msix` package from the Assets section.
3. Open the MSIX package using Windows App Installer and follow the installation prompts.
4. Open LiveBar from the Start menu after installation.

> [!IMPORTANT]
> If Windows reports an untrusted signing certificate, review the release documentation and verify the publisher and certificate before trusting it. Only use packages and certificates obtained from the official repository. Do not bypass Windows security protections.

The [Releases page](https://github.com/aryandas079/live_bar/releases) contains published versions, release notes and available installation assets.

### Uninstall

For the MSIX installation, use **Settings > Apps > Installed apps** and uninstall LiveBar. For the manual source installation described below, use the included `uninstall.bat` script.

## Screenshots

The showcase images combine individual activity cards for presentation. Expand the gallery to see the original application screenshots.

<details>
<summary><b>View all screenshots</b></summary>

<table>
  <tr>
    <td width="50%" align="center">
      <h4>Clock &amp; weather</h4>
      <a href="docs/screenshots/clock-card.png"><img src="docs/screenshots/clock-card.png" width="430" alt="Clock card with time, date, weather and shortcuts"></a>
    </td>
    <td width="50%" align="center">
      <h4>Music &amp; synced lyrics</h4>
      <a href="docs/screenshots/music-card.png"><img src="docs/screenshots/music-card.png" width="430" alt="Music card with artwork, lyrics, timeline and playback controls"></a>
    </td>
  </tr>
  <tr>
    <td align="center">
      <h4>Timer &amp; focus</h4>
      <a href="docs/screenshots/timer.png"><img src="docs/screenshots/timer.png" width="430" alt="Timer presets, duration controls, Pomodoro and stopwatch"></a>
    </td>
    <td align="center">
      <h4>Incoming calls</h4>
      <a href="docs/screenshots/call-card.png"><img src="docs/screenshots/call-card.png" width="430" alt="Incoming call with caller identity, decline and accept controls"></a>
    </td>
  </tr>
  <tr>
    <td align="center">
      <h4>Alarms</h4>
      <a href="docs/screenshots/alarm-card.png"><img src="docs/screenshots/alarm-card.png" width="430" alt="Windows Clock alarm with snooze and stop controls"></a>
    </td>
    <td align="center">
      <h4>File transfers</h4>
      <a href="docs/screenshots/file.png"><img src="docs/screenshots/file.png" width="430" alt="Explorer file-transfer progress with remaining files, speed and time"></a>
    </td>
  </tr>
  <tr>
    <td align="center">
      <h4>System monitor</h4>
      <a href="docs/screenshots/monitor.png"><img src="docs/screenshots/monitor.png" width="430" alt="CPU, GPU and memory usage"></a>
    </td>
    <td align="center">
      <h4>Network activity</h4>
      <a href="docs/screenshots/network.png"><img src="docs/screenshots/network.png" width="430" alt="Network ping, download and upload speeds"></a>
    </td>
  </tr>
</table>

</details>

## Customization

The companion **Customizer**, built with WinUI 3, allows you to personalize LiveBar without changing its source code.

- Change notch colors and appearance.
- Enable or disable individual activity modules.
- Configure the weather location and temperature units.

The Customizer and overlay share `%USERPROFILE%\.windowslive\settings.json`. Settings changes apply to the running notch, and weather location or unit changes made within the notch are reflected in the Customizer.

## Permissions and privacy

Some LiveBar features depend on Windows permissions, system interfaces and information exposed by third-party applications. Notification access, call controls, artwork and activity detection may vary depending on the permissions granted and the source application.

The diagnostic log, `app_debug.log`, is written beside the running executable in the source/manual deployment. It may contain application names, notification titles and activity changes. Review and redact sensitive information before sharing logs or screenshots.

Wi-Fi status reflects the computer's own network adapters. LiveBar does not scan the local network or enumerate devices connected to your router.

## Known limitations and troubleshooting

| Situation | What to check |
| :--- | :--- |
| MSIX installation fails | Check the Windows version, x64 architecture, publisher trust and App Installer error message. |
| Music or lyrics do not appear | Check that the source application exposes a recognized music session and correct track metadata. |
| Call controls do not appear | Check the source application's supported windows, notification access and available controls. |
| Bluetooth battery level is missing | The device and Windows must expose battery information. |
| Brightness controls do not respond | Brightness support depends on the display and its driver. |
| Weather is unavailable | Check connectivity and configured weather location. |
| File-transfer progress is missing | Check that Windows Explorer is displaying a supported copy dialog. |

For unresolved problems, open a [GitHub issue](https://github.com/aryandas079/live_bar/issues) with the LiveBar version, Windows build, steps to reproduce and relevant diagnostic information with personal data removed.

## Development

### Build and run from source

Install the .NET 10 SDK with Windows Desktop components, then run the following commands in PowerShell:

```powershell
git clone https://github.com/aryandas079/live_bar.git
cd live_bar
dotnet restore .\WindowsLive.csproj
dotnet run --project .\WindowsLive.csproj
```

These commands build and launch the WPF notch. The companion WinUI 3 Customizer is maintained in the `WindowsLive.WinUI3/` directory.

### Manual installation from source

```powershell
dotnet publish .\WindowsLive.csproj -c Release -o .\publish --no-self-contained
.\install.bat
```

The installer copies the published files to `%LOCALAPPDATA%\WindowsLive`, configures launch at sign-in and starts the overlay. Alternatively, launch `publish\WindowsLive.exe` directly.

To remove the manually installed application and its startup entries, run:

```powershell
.\uninstall.bat
```

The companion **LiveBar – Dynamic Desktop** app, built with WinUI 3, lets you change colours and notch style, enable individual modules, and set your weather location and temperature units.

**LiveBar – Dynamic Desktop** and the notch share `%USERPROFILE%\.windowslive\settings.json`. Changes apply to the running notch straight away. Weather location and unit changes made inside the notch also return to **LiveBar – Dynamic Desktop**.

## Permissions & privacy

Windows may request notification access or other system information when a related feature is first used. Available artwork, call controls, Clock details and privacy signals depend on the source app and the permissions you grant.

The diagnostic log, `app_debug.log`, is written beside the running executable. It can include application names, notification titles and activity changes. Review it before sharing.

Wi-Fi status reflects this computer's network adapters. LiveBar does not scan the local network or list devices connected to your router.

## Development

### Technology stack

| Layer | Technology | Purpose |
| :--- | :--- | :--- |
| **Application** | C# 14 · .NET 10 | Application logic and background services. |
| **Notch interface** | WPF · XAML · WPF-UI 4.3.0 | Cards, animation, controls and Fluent icons. |
| **LiveBar – Dynamic Desktop** | WinUI 3 · Windows App SDK 1.6 | Companion settings interface. |
| **Text rendering** | DirectWrite · Vortice.Direct2D1 3.9.0 | Notification text, colour emoji and emoji sequences. |
| **Media** | Windows Runtime media sessions | Track metadata, artwork, playback and timeline. |
| **Notifications & calls** | Windows notification listener · UI Automation | Notifications, call windows and Clock alarm controls. |
| **Audio** | Core Audio COM | Microphone activity, call detection and volume. |
| **Windows integration** | Win32 P/Invoke · COM | Window positioning, hit testing, topmost behaviour, capture exclusion and sharing. |
| **Brightness** | System.Management 9.0.2 · WMI | Brightness on supported displays and drivers. |
| **Startup** | Current-user registry | Launch at sign-in. |

### Repository structure

```text
WindowsLive.csproj        WPF notch project
App.xaml(.cs)             Startup, single-instance guard and logging
MainWindow.xaml(.cs)      Layout, activity selection and interactions
Controls/                Clock, music, call, alarm, shelf and transfer views
Models/                  Activity, notification and settings models
Services/                Windows integrations and background watchers
Resources/               Styles, icons and bundled assets
WindowsLive.WinUI3/       Companion LiveBar – Dynamic Desktop application
Scripts/                 Settings, window and overlay checks
docs/                    README visuals and original screenshots
install.bat              Install the published notch and enable startup
uninstall.bat            Remove the installed notch and startup entries
```

### Testing and validation

<details>
<summary><b>Available settings and interface checks</b></summary>

Run the following commands from the repository root using PowerShell:

| Command | Coverage |
| :--- | :--- |
| `powershell -File .\Scripts\Test-SettingsSync.ps1` | Settings round-trips, rapid saves, atomic replacement and malformed-file recovery in an isolated folder. |
| `powershell -File .\Scripts\Test-NotchSettings.ps1` | Saved geometry, accent, fullscreen behaviour, hover, module switches and weather settings. |
| `powershell -File .\Scripts\Test-NotchSettings.ps1 -PopupOnly` | Popup sizing, long messages and updates, with a preview under `scratch/notch-settings/`. |
| `powershell -File .\Scripts\Test-OverlayControls.ps1` | Isolated checks of start, stop and restart behaviour, preserving the installed overlay. |
| `powershell -File .\Scripts\Test-CustomizerMinimumSize.ps1` | Minimum window size, tiny resize requests, minimize and restore against the open LiveBar – Dynamic Desktop window. |

Hardware detection, weather connectivity, calls and alarms also require live validation using the relevant devices and applications.

</details>

## Releases and version history

Published builds, version history and release notes are available on the [GitHub Releases page](https://github.com/aryandas079/live_bar/releases). The initial public GitHub release is [v1.0.0](https://github.com/aryandas079/live_bar/releases/tag/v1.0.0).

## Community

Bug reports, feature suggestions, documentation improvements and pull requests are welcome.

| Resource | Link |
| :--- | :--- |
| Report a bug | [GitHub Issues](https://github.com/aryandas079/live_bar/issues) |
| Request a feature | [Open an issue](https://github.com/aryandas079/live_bar/issues/new) |
| Contribute | [Contribution Guide](CONTRIBUTING.md) |
| Report a vulnerability | [Security Policy](SECURITY.md) |
| Community guidelines | [Code of Conduct](CODE_OF_CONDUCT.md) |

When submitting an issue, include relevant version information, reproduction steps and screenshots or sanitized logs where appropriate. Please avoid posting sensitive notification or clipboard contents.

If you find LiveBar useful, consider starring the repository to support its development.

## License and disclaimer

LiveBar is distributed under the [Apache License 2.0](LICENSE). See the license file for the applicable terms.

LiveBar is an independently developed, open-source application. It is not affiliated with, endorsed by or sponsored by Microsoft, Apple or the third-party applications mentioned in this README. All third-party trademarks belong to their respective owners.

---

<div align="center">

**LiveBar – Dynamic Desktop**

Developed by [Aryan Das](https://github.com/aryandas079)

[Download](https://github.com/aryandas079/live_bar/releases/latest) · [Report an issue](https://github.com/aryandas079/live_bar/issues) · [Star the project](https://github.com/aryandas079/live_bar/stargazers)

Distributed under the [Apache License 2.0](LICENSE).

</div>
