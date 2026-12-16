## Summary

<!-- Briefly describe what this pull request changes and the user-visible reason for it. -->

## Related Issue

<!-- Link any related issue, e.g. Fixes #123 -->

## Area

- [ ] Dynamic Island Overlay (`WindowsLive.csproj` / WPF)
- [ ] Companion App (`WindowsLive.WinUI3` / WinUI 3)
- [ ] Shared Settings / Services / Watchers
- [ ] Packaging / Installer / Microsoft Store MSIX
- [ ] Documentation / Scripts / Repository Meta

## Verification

Describe the build and manual/script checks you ran locally (do not claim checks passed unless you ran them after your final edit):

- [ ] `dotnet restore .\WindowsLive.csproj`
- [ ] `dotnet build .\WindowsLive.csproj -c Release`
- [ ] `dotnet build .\WindowsLive.WinUI3\WindowsLive.WinUI3.csproj -c Release -p:Platform=x64` (if WinUI 3 / packaging changed)
- [ ] Relevant PowerShell checks in `Scripts\` (specify below):

```powershell
# Paste exact commands and results observed
```

## Screenshots / Screen Recordings (if UI changed)

<!-- Attach before/after screenshots or short recordings without exposing personal notifications or secrets. -->

## Checklist

- [ ] Changes follow existing C# / XAML conventions and preserve nullable annotations.
- [ ] Background watchers and UI Automation / Windows API calls handle unavailable permissions or sessions gracefully without blocking the UI thread.
- [ ] Documentation (`README.md`, `CHANGELOG.md`, `PRIVACY.md`, etc.) is updated if behavior, permissions, or setup changed.
- [ ] No build artifacts (`bin/`, `obj/`, `publish/`), logs, secrets, or local settings are committed.
- [ ] Read and followed [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
