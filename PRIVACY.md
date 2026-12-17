# Privacy Policy

**Last updated:** December 17, 2026

**LiveBar – Dynamic Desktop** respects your privacy. The application is built to run locally on your Windows PC without user accounts, advertising SDKs, analytics trackers, or telemetry servers.

## 1. Data Processed Locally on Your Device

To render live Dynamic Island activities and keep the companion app synchronized with the overlay, LiveBar – Dynamic Desktop accesses the following Windows APIs strictly on your local machine:

- **Windows Notification Listener (`userNotificationListener`):** When notification cards are enabled, reads active toast notification titles, body text, and app metadata locally so previews can appear in the notch. Nothing is logged remotely or uploaded.
- **Media Sessions (SMTC):** Reads currently playing track metadata, playback state, and album artwork exposed by media apps on your device.
- **Camera & Microphone Privacy Signals:** Queries Windows device-usage indicators solely to display Green (Camera) and Orange (Microphone) privacy dots and recording timers. Audio or video streams are never transmitted or uploaded.
- **Window Bounds & Accessibility (UI Automation):** Inspects active window bounds locally to tuck the notch away during maximized/fullscreen apps, detect supported call/alarm windows, and render inline call or timer controls.
- **Clipboard & Drop Shelf:** Temporarily holds text, images, or file paths only while staged in the Drop Shelf or triggered via Copy/Share actions on your device.
- **System & Network Status:** Reads local battery, power mode, CPU/GPU/memory usage, Bluetooth battery level, and network adapter throughput. LiveBar – Dynamic Desktop does not scan your router or external network devices.
- **Startup Registration:** On Microsoft Store / MSIX builds, LiveBar – Dynamic Desktop uses the standard `Windows.ApplicationModel.StartupTask` API (`windows.startupTask`) so Windows manages launch at sign-in (`Overlay\WindowsLive.exe`) cleanly and honors user choices made in **Windows Settings > Apps > Startup**, **Task Manager**, or the in-app toggle. On manual source/unpackaged deployments (`install.bat`), standard current-user startup entries are used when enabled.

## 2. Declared Package Capabilities (Microsoft Store / MSIX)

LiveBar – Dynamic Desktop declares only the minimum capabilities needed for its core features and does **not** use `unvirtualizedResources` or bypass MSIX container virtualization:

- **`runFullTrust`:** Required for the WinUI 3 companion application and bundled WPF Dynamic Island desktop overlay (`Overlay\WindowsLive.exe`) to display a non-activating topmost HUD, detect maximized/fullscreen windows locally, and support Windows Shell drag-and-drop and UI Automation controls.
- **`userNotificationListener`:** Required only to read active Windows toast notifications locally when the Notifications module is enabled so previews and actions appear on the Dynamic Island.

## 3. Optional Network Requests

LiveBar – Dynamic Desktop sends outbound network requests only for features that require external metadata or user-configured feeds:

- **Weather Updates:** When weather display is active, queries [Open-Meteo](https://open-meteo.com/) (`geocoding-api.open-meteo.com` and `api.open-meteo.com`) using your configured city/coordinates and temperature unit (`°C` / `°F`). If location is set to Auto with no city specified, queries `ip-api.com` to approximate city/coordinates.
- **Synced Lyrics:** When media playback is active and lyrics lookup is enabled, queries [LRCLIB](https://lrclib.net/) (`lrclib.net`) using only track artist, title, and duration.
- **Calendar Feeds:** If you configure an optional calendar ICS/webcal feed URL, fetches events directly from that configured URL.

No personal accounts, device identifiers, or usage analytics are included in any request.

## 4. Local Storage and Diagnostic Logs

- **Settings:** Stored locally at `%USERPROFILE%\.windowslive\settings.json`.
- **Diagnostic Logs:** `customizer_debug.log` (under `%USERPROFILE%\.windowslive\`) and `app_debug.log` (under `%USERPROFILE%\.windowslive\` for packaged MSIX installations, or beside the executable for source/manual deployments) may record app names, notification titles, or activity state changes to help diagnose issues. LiveBar never writes into protected installation directories. Review and redact logs before sharing them publicly.

## 5. Your Controls & Data Removal

- Disable individual modules (Notifications, Media, Lyrics, Weather, Calls, Alarms, Transfers, Privacy Indicators, etc.) or **Launch on Windows Startup** at any time in **LiveBar – Dynamic Desktop**.
- Manage or override startup anytime in **Windows Settings > Apps > Startup** or **Task Manager > Startup apps**.
- Revoke Notification access anytime in **Windows Settings -> Privacy & security -> Notifications**.
- Delete all stored settings and logs by removing `%USERPROFILE%\.windowslive\` and uninstalling the app (or running `uninstall.bat` for local builds).

## 6. Contact & Support

- **Website & Source Repository:** [github.com/aryandas079/live_bar](https://github.com/aryandas079/live_bar)
- **Support & Issue Tracker:** [SUPPORT.md](SUPPORT.md) · [GitHub Issues](https://github.com/aryandas079/live_bar/issues)
- **Security Reporting:** [SECURITY.md](SECURITY.md)
- **Developer:** **Aryan Das** — GitHub ([@aryandas079](https://github.com/aryandas079)) · LinkedIn ([@iam-aryandas](https://www.linkedin.com/in/iam-aryandas/))
