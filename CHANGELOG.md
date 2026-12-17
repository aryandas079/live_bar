# Changelog

All notable changes to **LiveBar – Dynamic Desktop** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project uses Windows MSIX four-part version numbers (`Major.Minor.Build.Revision`) for Store packages.

## [Unreleased]

## [1.0.3.0] - 2026-12-17

### Changed
- Replaced `unvirtualizedResources` and manifest virtualization exclusions with the official `Windows.ApplicationModel.StartupTask` (`desktop:Extension Category="windows.startupTask"`) launching `Overlay\WindowsLive.exe` directly at Windows sign-in for Microsoft Store Policy 10.6.3 compliance.
- Updated `WindowsLive.WinUI3` to compile its native `Windows.ApplicationModel.StartupTask` service and synchronize the **Launch on Windows Startup** toggle cleanly across `Enabled`, `Disabled`, `DisabledByUser`, `DisabledByPolicy`, and `EnabledByPolicy` states without overriding user choices made in Windows Settings or Task Manager.
- Preserved current-user registry startup behavior for unpackaged deployments (`install.bat` / source runs) while skipping registry writes when running inside MSIX.
- Updated MSIX overlay logging (`app_debug.log` under `%USERPROFILE%\.windowslive\`) and `unlock_click.wav` cache paths (`%LOCALAPPDATA%\WindowsLive\`) so the packaged overlay never attempts writes into protected installation directories.
- Updated `PRIVACY.md`, `README.md`, `SUPPORT.md`, and `StoreRelease/LiveBarDynamicDesktop.readme` to remove restricted capability claims and document verified Store certification notes and support contacts.

## [1.0.2.0] - 2026-12-16

### Added
- Repository community, privacy, support, roadmap, author, issue, pull request, and funding documentation.

### Added
- Rebranded the companion WinUI 3 app and Microsoft Store listing to **LiveBar – Dynamic Desktop** (`aryandas.LiveBarDynamicDesktop`).
- Bundled the self-contained WPF Dynamic Island overlay (`Overlay\WindowsLive.exe`) directly inside the signed MSIX package.
- Added Notch Theme selection on the WinUI 3 Home screen: **Dark**, **Light**, **Tint with System Theme**, and **Translucent**.
- Added **Clipboard & Drag-and-Drop Shelf** card with item previews/thumbnails, Copy All, Windows Share sheet integration, Clear, and drag-out support.
- Added built-in **Notch Timer**, Pomodoro / Stopwatch controls, and **Calendar Events** reminders.
- Added **Call**, **Alarm** (Snooze / Stop), **File Transfer / Explorer Copy**, **System Monitor** (CPU / GPU / RAM), and **Network** (ping / download / upload) activity cards.
- Added **Voice & Screen Recording** reactive waveform indicator with inline Pause/Resume/Stop controls.
- Added DirectWrite / Direct2D notification text rendering with color emoji support, source app icons, and actionable notification buttons.
- Added **Privacy Indicator Lights** (Green for Camera, Orange for Microphone) and **Mobile Hotspot** status pills with connected device count.

### Changed
- Upgraded island morphing animations to 120 fps spring-eased transitions and introduced a clean empty idle notch mode (expands Clock & Weather on click).
- Standardized transient status alerts (Wi-Fi, Hotspot, Unlock, Do Not Disturb, Night Light, Power Mode, Bluetooth battery, Charging, and Toast notifications) to a 5-second auto-dismiss duration.
- Improved Windows Clock timer and alarm detection reliability and inline Pause/Cancel responsiveness.
- Preserved shared real-time sync between **LiveBar – Dynamic Desktop** and the overlay via `%USERPROFILE%\.windowslive\settings.json`.

### Fixed
- Resolved theme initialization startup crashes and improved notch hover/click responsiveness and layout stability.

## [1.0.0.0] - 2026-12-06

### Added
- Initial release of the **Windows Live** Dynamic Island notch overlay (WPF, .NET 10) and companion WinUI 3 settings interface (Windows App SDK 1.6).
- Live media session playback controls, album artwork, equalizer bars, and synced kinetic lyrics.
- Automatic hide-on-maximized / fullscreen window detection with configurable hover reveal zone below the webcam.
- `install.bat`, `uninstall.bat`, and PowerShell verification scripts under `Scripts/`.

[Unreleased]: https://github.com/aryandas079/live_bar/compare/99103e2...HEAD
[1.0.2.0]: https://github.com/aryandas079/live_bar/commit/99103e2
[1.0.0.0]: https://github.com/aryandas079/live_bar/commits/main
