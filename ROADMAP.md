# Roadmap

This roadmap outlines the current milestones and planned direction for **LiveBar – Dynamic Desktop**. Priorities may shift based on community feedback, Windows platform updates, and Microsoft Store certification requirements.

## Shipped (v1.0.2.0)

- Unified **LiveBar – Dynamic Desktop** WinUI 3 settings & control center bundled with the self-contained WPF overlay in a signed Microsoft Store MSIX package.
- Four Notch Themes (**Dark**, **Light**, **Tint with System Theme**, **Translucent**) and attached vs. floating pill styles.
- Live Media controls with synced lyrics, built-in Timer / Pomodoro / Stopwatch, Alarms, Calls, Recording waveform & controls, File Transfer / Copy progress, Drop Shelf, Privacy lights, and 5-second system status alerts.
- Auto-hide in maximized/fullscreen windows with customizable webcam hover reveal zone.

## Near-Term (v1.1)

- **Multi-Monitor Positioning:** Explicit monitor selection and per-display top-center / bezel alignment presets.
- **Custom Quick Actions & Keyboard Shortcuts:** Global hotkeys to toggle, peek, pin, or clear the Drop Shelf and timers.
- **Localization:** Community-driven translations (`x:Uid` / `.resw`) for the WinUI 3 app and notch card labels.
- **Automated Test Expansion:** Expand coverage alongside the PowerShell checks in `Scripts/` for theme switching and card layout sizing.

## Medium-Term (v1.2+)

- **ARM64 Native Support:** Dedicated `arm64` MSIX build alongside `x64` for Snapdragon Copilot+ PCs.
- **Plugin / Widget Hooks:** Structured extension points for custom live activities (e.g., build pipelines, download managers, smart-home quick states).
- **Enhanced Calendar Integrations:** Direct read-only integrations for Windows Calendar / ICS feeds in addition to notification-based reminders.

## Long-Term Ideas

- Adaptive notch avoidance around Windows 11 snap layouts and custom taskbar positions (top-docked workflows).
- Profile presets (Work, Gaming, Focus, Presentation) that switch active notch modules and theme automatically.

---

Have an idea or want to help build a milestone? Open a [Feature Request](.github/ISSUE_TEMPLATE/feature_request.yml) or read [CONTRIBUTING.md](CONTRIBUTING.md).
