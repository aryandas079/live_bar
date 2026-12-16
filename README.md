<div align="center"> 
  
# LiveBar – Dynamic Desktop

**Your desktop. More alive.**

A dynamic, customizable desktop companion for Windows 11. 
Music, calls, timers and system activity, close at hand.

<p>
  <img src="https://img.shields.io/badge/Windows-11-0078D4?style=flat-square" alt="Windows 11">
  <img src="https://img.shields.io/badge/C%23-14-512BD4?style=flat-square" alt="C# 14">
  <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&amp;logo=dotnet&amp;logoColor=white" alt=".NET 10">
  <img src="https://img.shields.io/badge/UI-WPF%20%2B%20WinUI%203-0078D4?style=flat-square" alt="WPF and WinUI 3">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-Apache%202.0-52805F?style=flat-square" alt="Apache License 2.0"></a> 
  [![Release](https://img.shields.io/github/v/release/aryandas079/live_bar)](https://github.com/aryandas079/live_bar/releases/latest)
  [![Downloads](https://img.shields.io/github/downloads/aryandas079/live_bar/total)](https://github.com/aryandas079/live_bar/releases)
  [![Stars](https://img.shields.io/github/stars/aryandas079/live_bar)](https://github.com/aryandas079/live_bar/stargazers)
  [![Issues](https://img.shields.io/github/issues/aryandas079/live_bar)](https://github.com/aryandas079/live_bar/issues)
  [![Last Commit](https://img.shields.io/github/last-commit/aryandas079/live_bar)](https://github.com/aryandas079/live_bar/commits/main)
</p>

<p align="center">
  <a href="https://github.com/aryandas079/live_bar/releases/latest">
    <img src="https://img.shields.io/badge/Download-LiveBar-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="Download LiveBar">
  </a>
</p> 

<p>
  <a href="#the-notch"><b>Explore</b></a> &nbsp; · &nbsp;
  <a href="#get-started"><b>Get started</b></a> &nbsp; · &nbsp;
  <a href="#make-it-yours"><b>Customize</b></a> &nbsp; · &nbsp;
  <a href="#development"><b>Development</b></a> &nbsp; · &nbsp;
  <a href="CONTRIBUTING.md"><b>Contribute</b></a>
</p>

<img src="docs/assets/showcase-activities.png" width="960" alt="Windows Live presentation overview showing music with lyrics, clock and weather, timer controls, an incoming call and an alarm">

</div>

## The notch

Windows Live puts a small, animated notch at the top of your desktop. Hover to open the current activity, control playback, check a timer or respond to a call. Drop files onto the notch to keep them on the shelf or open the Windows share sheet.

| Stay in the moment | Keep an eye on your desktop |
| :--- | :--- |
| **Music & lyrics** — artwork, playback controls and lyrics that follow the track. | **System monitor** — CPU, GPU and memory usage. |
| **Calls & alarms** — incoming calls, in-call status, snooze and stop controls. | **Network & transfers** — ping, download, upload and Explorer copy progress. |
| **Clock & focus** — weather, timers, Pomodoro sessions and a stopwatch. | **Connections & privacy** — Bluetooth, Wi-Fi, hotspot and recording indicators. |
| **Clipboard & shelf** — recent copied text, image previews and files to share. | **Daily activity** — calendar reminders, notifications, charging and power status. |

### Music, calls and focus

**Music that follows you.** The music card brings together track artwork, playback controls and synced lyrics. Matching uses the artist, title and track length to reduce incorrect results. Browser music from Spotify, YouTube Music, Apple Music, SoundCloud, Deezer and Tidal appears when the session or window identifies it as music. Videos, Shorts and Reels stay out of the music card.

**Calls within reach.** Incoming calls show the caller, source app, Accept and hang-up controls. Active calls show an in-call indicator and moving bars, with a hang-up button that clears when the call ends.

**Time to focus.** The clock card includes the time, date and weather, a clipboard and shelf shortcut, and timer controls. Start a Pomodoro session with 25 minutes of focus and a 5-minute break, or use the stopwatch. A recording indicator shows when microphone or screen recording activity is detected.

**Alarms you can act on.** When a Windows Clock alarm rings, an amber card offers Snooze and Stop. These actions use the Clock app's own controls.

<details>
<summary><b>Supported call sources</b></summary>

Calls can be read from the call windows of WhatsApp, Phone Link, Teams, Zoom, Telegram, Signal, Skype, Webex and Discord. Messenger, Instagram and other social calls relayed through Phone Link can be read from notifications.

Detection and available actions depend on what the source app exposes to Windows.

</details>

### System activity in view

<p align="center">
  <img src="docs/assets/showcase-status.png" width="640" alt="Presentation overview of Windows Live system monitor, network activity and file-transfer progress cards">
</p>

| Activity | What appears |
| :--- | :--- |
| **System monitor** | CPU, GPU and RAM usage, available from the notch's dropdown. |
| **Network** | Ping, download and upload speed on a dedicated page. |
| **File transfers** | Progress, files remaining, transfer speed and estimated time left, read from the Windows Explorer copy dialog. |
| **Bluetooth** | A brief connection card with the device name, type and battery level when Windows reports it. |
| **Wi-Fi & hotspot** | An animated Wi-Fi glyph and a hotspot indicator. |
| **Battery & system** | Charging, volume, brightness, power mode, Focus Assist and Night Light activity. |
| **Privacy & lock state** | Camera, microphone and recording activity, plus lock and unlock animations. |
| **Calendar & notifications** | Upcoming calendar reminders and recent Windows notifications. |

### A place for the things you copy

The clipboard keeps recent copied text, with **Copy** and **Remove** actions for each item. The shelf holds files dropped onto the notch or its card, with image previews and file icons. Drag a file back out, choose **Share** to open the Windows share sheet, or right-click to remove it from the shelf.

<details>
<summary><b>Browse the original app screenshots</b></summary>

The overview panels above arrange the app's cards for presentation. Open an original screenshot below to inspect the captured interface.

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

## Get started

### Download and install

1. Visit the [latest release](https://github.com/aryandas079/live_bar/releases/latest).
2. Download the x64 MSIX package.
3. Open the package and follow the installation instructions.
4. Launch LiveBar from the Start menu.

For sideloaded packages, certificate trust may be required.
Only trust certificates obtained from the official repository
after verifying their authenticity. 

### Requirements

| | Requirement |
| :--- | :--- |
| **Operating system** | Windows 11. The project targets `net10.0-windows10.0.22621.0`. |
| **Build from source** | .NET 10 SDK with Windows Desktop components. |
| **Run a published build** | .NET 10 Windows Desktop Runtime for a framework-dependent publish. |

### Run from source

From the repository folder, restore and launch the notch.

```powershell
dotnet restore .\WindowsLive.csproj
dotnet run --project .\WindowsLive.csproj
```

### Manual installation from source 

Create the Release files, then run the installer.

```powershell
dotnet publish .\WindowsLive.csproj -c Release -o .\publish --no-self-contained
.\install.bat
```

The installer copies `publish\` to `%LOCALAPPDATA%\WindowsLive`, configures launch at sign-in and starts the app. You can also launch `publish\WindowsLive.exe` directly.

To remove the installed app and its startup entries, run `uninstall.bat`.

## Make it yours

The companion **Customizer**, built with WinUI 3, lets you change colours and notch style, enable individual modules, and set your weather location and temperature units.

The Customizer and notch share `%USERPROFILE%\.windowslive\settings.json`. Changes apply to the running notch straight away. Weather location and unit changes made inside the notch also return to the Customizer.

## Permissions & privacy

Windows may request notification access or other system information when a related feature is first used. Available artwork, call controls, Clock details and privacy signals depend on the source app and the permissions you grant.

The diagnostic log, `app_debug.log`, is written beside the running executable. It can include application names, notification titles and activity changes. Review it before sharing.

Wi-Fi status reflects this computer's network adapters. Windows Live does not scan the local network or list devices connected to your router.

## Development

### Technology

| Layer | Technology | Purpose |
| :--- | :--- | :--- |
| **Application** | C# 14 · .NET 10 | Application logic and background services. |
| **Notch interface** | WPF · XAML · WPF-UI 4.3.0 | Cards, animation, controls and Fluent icons. |
| **Customizer** | WinUI 3 · Windows App SDK 1.6 | Companion settings interface. |
| **Text rendering** | DirectWrite · Vortice.Direct2D1 3.9.0 | Notification text, colour emoji and emoji sequences. |
| **Media** | Windows Runtime media sessions | Track metadata, artwork, playback and timeline. |
| **Notifications & calls** | Windows notification listener · UI Automation | Notifications, call windows and Clock alarm controls. |
| **Audio** | Core Audio COM | Microphone activity, call detection and volume. |
| **Windows integration** | Win32 P/Invoke · COM | Window positioning, hit testing, topmost behaviour, capture exclusion and sharing. |
| **Brightness** | System.Management 9.0.2 · WMI | Brightness on supported displays and drivers. |
| **Startup** | Current-user registry | Launch at sign-in. |

### Repository layout

```text
WindowsLive.csproj        WPF notch project
App.xaml(.cs)             Startup, single-instance guard and logging
MainWindow.xaml(.cs)      Layout, activity selection and interactions
Controls/                Clock, music, call, alarm, shelf and transfer views
Models/                  Activity, notification and settings models
Services/                Windows integrations and background watchers
Resources/               Styles, icons and bundled assets
WindowsLive.WinUI3/       Companion Customizer application
Scripts/                 Settings, window and overlay checks
docs/                    README visuals and original screenshots
install.bat              Install the published notch and enable startup
uninstall.bat            Remove the installed notch and startup entries
```

### Checks

<details>
<summary><b>Settings and interface checks</b></summary>

Run these commands from the repository folder.

| Command | Coverage |
| :--- | :--- |
| `powershell -File .\Scripts\Test-SettingsSync.ps1` | Settings round-trips, rapid saves, atomic replacement and malformed-file recovery in an isolated folder. |
| `powershell -File .\Scripts\Test-NotchSettings.ps1` | Saved geometry, accent, fullscreen behaviour, hover, module switches and weather settings. |
| `powershell -File .\Scripts\Test-NotchSettings.ps1 -PopupOnly` | Popup sizing, long messages and updates, with a preview under `scratch/notch-settings/`. |
| `powershell -File .\Scripts\Test-OverlayControls.ps1` | Isolated checks of start, stop and restart behaviour, preserving the installed overlay. |
| `powershell -File .\Scripts\Test-CustomizerMinimumSize.ps1` | Minimum window size, tiny resize requests, minimize and restore against the open Customizer. |

Hardware detection, weather connectivity, calls and alarms also need live checks with the relevant apps and devices.

</details>

## Community

Help improve LiveBar by contributing, reporting bugs,
suggesting features or sharing the project.

| Resource | Link |
|---|---|
| Report a bug | [GitHub Issues](https://github.com/aryandas079/live_bar/issues) |
| Request a feature | [Feature Requests](https://github.com/aryandas079/live_bar/issues/new) |
| Contribute | [Contribution Guide](CONTRIBUTING.md) |
| Security | [Security Policy](SECURITY.md) |
| Community guidelines | [Code of Conduct](CODE_OF_CONDUCT.md) |

If you find LiveBar useful, consider starring the repository. 

## Disclaimer

LiveBar is an independently developed, open-source
application. It is not affiliated with, endorsed by,
or sponsored by Microsoft or Apple.

All third-party trademarks belong to their respective owners. 

<p align="center">
  <b>Windows Live</b><br>
  Distributed under the <a href="LICENSE">Apache License 2.0</a>.
</p> 
