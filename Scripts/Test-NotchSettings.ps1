param([switch]$PopupOnly, [switch]$RecordingOnly, [switch]$LiveRecording)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('WindowsLive.NotchSettings.' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null

# Exercise production XAML, settings watcher and window code in an isolated host.
# Disable background OS watchers and replace startup registration/network I/O;
# no user settings, startup entries, media or recording applications are changed.
foreach ($directory in @('Controls', 'Models', 'Resources', 'Services')) {
    Copy-Item (Join-Path $projectRoot $directory) $testRoot -Recurse
}
foreach ($file in @('WindowsLive.csproj', 'App.xaml', 'MainWindow.xaml', 'MainWindow.xaml.cs')) {
    Copy-Item (Join-Path $projectRoot $file) $testRoot
}
$modelPath = Join-Path $testRoot 'Models/IslandSettings.cs'
$model = (Get-Content $modelPath -Raw).Replace(
    'Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".windowslive")',
    'Path.Combine(AppContext.BaseDirectory, "test-settings")')
Set-Content $modelPath $model
$windowPath = Join-Path $testRoot 'MainWindow.xaml.cs'
$windowCode = Get-Content $windowPath -Raw
$start = $windowCode.IndexOf('            // Launch heavy background watchers')
$end = $windowCode.IndexOf('            App.Log("Initializing LyricsService', $start)
if ($start -lt 0 -or $end -lt $start) { throw 'Background watcher isolation hook changed.' }
$windowCode = $windowCode.Remove($start, $end - $start)
Set-Content $windowPath $windowCode
$mediaPath = Join-Path $testRoot 'Services/MediaManager.cs'
Set-Content $mediaPath ((Get-Content $mediaPath -Raw).Replace('_ = InitializeAsync();', '// Media sessions are supplied by the isolated test.'))
$weatherPath = Join-Path $testRoot 'Services/WeatherService.cs'
$weatherCode = (Get-Content $weatherPath -Raw).Replace(
    'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)', 'AppContext.BaseDirectory').Replace(
    'private static readonly HttpClient _httpClient = new()',
    'private static readonly HttpClient _httpClient = new(new SettingsChecks.WeatherHandler())')
Set-Content $weatherPath $weatherCode
@'
namespace WindowsLive.Services;
public static class AutoStartService
{
    public static Action<string>? Log { get; set; }
    public static bool Enabled;
    public static bool EnsureAutoStartRegistered() { Enabled = true; return true; }
    public static bool DisableAutoStart() { Enabled = false; return true; }
}
'@ | Set-Content (Join-Path $testRoot 'Services/AutoStartService.cs')
$projectPath = Join-Path $testRoot 'WindowsLive.csproj'
$project = (Get-Content $projectPath -Raw).Replace('<ApplicationManifest>app.manifest</ApplicationManifest>',
    '<StartupObject>WindowsLive.SettingsChecks.Program</StartupObject>')
Set-Content $projectPath $project
$checksCode = Get-Content (Join-Path $PSScriptRoot 'NotchSettingsChecks.cs.txt') -Raw
if ($PopupOnly) {
    $start = $checksCode.IndexOf('            Save(s => { s.IsNotchAttachedMode')
    $end = $checksCode.IndexOf('            Save(s => { s.EnableNotifications = true; s.CompactWidth = 140;', $start)
    if ($start -lt 0 -or $end -lt $start) { throw 'Popup check selection hook changed.' }
    $checksCode = $checksCode.Remove($start, $end - $start)
}
Set-Content (Join-Path $testRoot 'Program.cs') $checksCode
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$checkArgs = @()
if ($RecordingOnly) { $checkArgs += '--recording-only' }
if ($LiveRecording) { $checkArgs += '--live-recording' }
dotnet run --project $projectPath -c Release -p:NuGetAudit=false --disable-build-servers -- @checkArgs
$checksExitCode = $LASTEXITCODE
$previewDirectory = Join-Path $projectRoot 'scratch/notch-settings'
New-Item -ItemType Directory -Path $previewDirectory -Force | Out-Null
Get-ChildItem (Join-Path $testRoot 'bin') -Filter 'notification-*.png' -Recurse | Copy-Item -Destination $previewDirectory -Force
if ($checksExitCode -ne 0) { throw "Notch settings checks failed. Isolated sources: $testRoot" }
