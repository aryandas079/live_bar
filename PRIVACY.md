# Privacy Policy

**Last updated:** December 16, 2026

**LiveBar – Dynamic Desktop** respects your privacy. The application is built to run locally on your Windows PC without user accounts, advertising SDKs, analytics trackers, or telemetry servers.

## 1. Data Processed Locally on Your Device

To render live Dynamic Island activities and keep the companion app synchronized with the overlay, LiveBar – Dynamic Desktop accesses the following Windows APIs strictly on your local machine:

- **Windows Notification Listener (`userNotificationListener`):** When notification cards are enabled, reads active toast notification titles, body text, and app metadata locally so previews can appear in the notch. Nothing is logged remotely or uploaded.
- **Media Sessions (SMTC):** Reads currently playing track metadata, playback state, and album artwork exposed by media apps on your device.
- **Camera & Microphone Privacy Signals:** Queries Windows device-usage indicators solely to display Green (Camera) and Orange (Microphone) privacy dots and recording timers. Audio or video streams are never transmitted or uploaded.
- **Window Bounds & Accessibility (UI Automation):** Inspects active window bounds locally to tuck the notch away during maximized/fullscreen apps, detect supported call/alarm windows, and render inline call or timer controls.
- **Clipboard & Drop Shelf:** Temporarily holds text, images, or file paths only while staged in the Drop Shelf or triggered via Copy/Share actions on your device.
- **System & Network Status:** Reads local battery, power mode, CPU/GPU/memory usage, Bluetooth battery level, and network adapter throughput. LiveBar – Dynamic Desktop does not scan your router or external network devices.
- **Startup Registration (`unvirtualizedResources`):** Writes/removes a standard current-user Windows startup entry only when **Launch on Windows Startup** is enabled by you.

## 2. Optional Network Requests

LiveBar – Dynamic Desktop sends outbound network requests only for features that require external metadata or user-configured feeds:

- **Weather Updates:** When weather display is active, queries [Open-Meteo](https://open-meteo.com/) (`geocoding-api.open-meteo.com` and `api.open-meteo.com`) using your configured city/coordinates and temperature unit (`°C` / `°F`). If location is set to Auto with no city specified, queries `ip-api.com` to approximate city/coordinates.
- **Synced Lyrics:** When media playback is active and lyrics lookup is enabled, queries [LRCLIB](https://lrclib.net/) (`lrclib.net`) using only track artist, title, and duration.
- **Calendar Feeds:** If you configure an optional calendar ICS/webcal feed URL, fetches events directly from that configured URL.

No personal accounts, device identifiers, or usage analytics are included in any request.

## 3. Local Storage and Diagnostic Logs

- **Settings:** Stored locally at `%USERPROFILE%\.windowslive\settings.json`.
- **Diagnostic Logs:** `customizer_debug.log` (under `%USERPROFILE%\.windowslive\`) and `app_debug.log` (beside the running executable) may record app names, notification titles, or activity state changes to help diagnose issues. Review and redact logs before sharing them publicly.

## 4. Your Controls & Data Removal

- Disable individual modules (Notifications, Media, Lyrics, Weather, Calls, Alarms, Transfers, Privacy Indicators, etc.) at any time in **LiveBar – Dynamic Desktop**.
- Revoke Notification access anytime in **Windows Settings -> Privacy & security -> Notifications**.
- Delete all stored settings and logs by removing `%USERPROFILE%\.windowslive\` and uninstalling the app (or running `uninstall.bat` for local builds).

## 5. Contact

For privacy or security questions, review [SECURITY.md](SECURITY.md) or contact **Aryan Das** via GitHub ([@aryandas079](https://github.com/aryandas079)).
