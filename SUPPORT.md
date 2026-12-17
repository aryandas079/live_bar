# Support

Need help installing, configuring, or troubleshooting **LiveBar – Dynamic Desktop**? Start with the checks below before opening an issue.

## 1. Quick Troubleshooting

- **Overlay service is stopped or not visible:** Open **LiveBar – Dynamic Desktop** and check **General -> Dynamic Island Overlay Service -> Start / Restart**. If a maximized or fullscreen app is in the foreground, hover just below the webcam or toggle **Hide in Maximized & Fullscreen Windows**.
- **Notifications or Clock alarms/timers do not appear:** Verify that Windows **Notifications** access is enabled for **LiveBar – Dynamic Desktop** under **Windows Settings -> Privacy & security -> Notifications**, and confirm the module toggle is enabled in the app.
- **Weather shows no data:** Check your city name on the **Weather** section and click **Save & Sync**. Ensure outbound HTTPS access is available.
- **Settings or logs location:** Configuration and packaged logs (`settings.json`, `customizer_debug.log`, and MSIX `app_debug.log`) live in `%USERPROFILE%\.windowslive\`. For manual/source deployments, `app_debug.log` is written beside the running overlay executable. You can open `%USERPROFILE%\.windowslive\` quickly from **About & Tools -> Open Settings & Logs Folder**.
- **Local sideloading certificate trust:** If installing the standalone `.msix` from `StoreRelease/` outside Microsoft Store, import the matching `.cer` certificate into **Trusted People** (`Local Machine` or `Current User`) as documented in [StoreRelease/LiveBarDynamicDesktop.readme](StoreRelease/LiveBarDynamicDesktop.readme).

## 2. Diagnostic Checks (Source Builds)

When running from the repository folder, you can validate settings sync, window sizing, and overlay lifecycle with the scripts in `Scripts\`:

```powershell
powershell -File .\Scripts\Test-SettingsSync.ps1
powershell -File .\Scripts\Test-NotchSettings.ps1
powershell -File .\Scripts\Test-OverlayControls.ps1
powershell -File .\Scripts\Test-CustomizerMinimumSize.ps1
```

## 3. Opening a Support or Bug Issue

If the issue persists, open a report on GitHub:
- **Bugs & crashes:** [Report a Bug](https://github.com/aryandas079/live_bar/issues/new?template=bug_report.yml)
- **Feature ideas & questions:** [Request a Feature](https://github.com/aryandas079/live_bar/issues/new?template=feature_request.yml)
- **Existing issues:** [Search Issues](https://github.com/aryandas079/live_bar/issues)

Please attach Windows version (`winver`), app version, reproduction steps, and **redacted** logs (never include personal data, tokens, or private notifications).

## 4. Security & Conduct

- **Security vulnerabilities:** Do not post publicly. Follow [SECURITY.md](SECURITY.md).
- **Community guidelines:** Follow [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
