using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WindowsLive.Models;
using WindowsLive.Services;
using WinRT.Interop;

namespace WindowsLive.WinUI3;

public sealed partial class MainWindow : Window
{
    private const int MinimumWindowWidth = 800;
    private const int MinimumWindowHeight = 600;
    private const string DefaultStartupSubtitle = "Automatically start LiveBar – Dynamic Desktop when you sign in to Windows.";
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmNcDestroy = 0x0082;
    private static readonly SUBCLASSPROC WindowSubclassCallback = HandleWindowMessage;

    private static readonly string OverlayExePath = ResolveOverlayExePath();

    private static string ResolveOverlayExePath()
    {
        string bundled = Path.Combine(AppContext.BaseDirectory, "Overlay", "WindowsLive.exe");
        if (File.Exists(bundled)) return bundled;

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsLive",
            "WindowsLive.exe");
    }

    private IslandSettings _settings = new();
    private readonly OverlayProcessController _overlay = new(OverlayExePath);
    private bool _isLoading = true;
    private bool _isServiceBusy;
    private bool _isStatusRefreshBusy;
    private bool _isStartupBusy;
    private bool _isStartupSyncBusy;
    private StartupStatus? _currentStartupStatus;
    private bool _hasPendingSave;
    private string _lastSettingsSnapshot = string.Empty;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _saveDebounceTimer;
    private AppWindow? _appWindow;
    private bool _isEnforcingMinimumSize;

    public MainWindow()
    {
        App.Log("MainWindow ctor: InitializeComponent...");
        InitializeComponent();
        App.Log("MainWindow ctor: InitializeComponent done.");
        AutoStartService.Log = App.Log;

        Title = "LiveBar – Dynamic Desktop";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _saveDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            if (_hasPendingSave)
            {
                _hasPendingSave = false;
                SaveCurrentSettings();
            }
        };

        _isLoading = true;
        ConfigureWindowSize();
        ConfigureSliderRanges();
        LoadSettingsIntoUi();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _isLoading = false;
        });
        _ = RefreshOverlayStatusAsync();
        if (!File.Exists(SharedSettingsStore.SettingsFilePath))
        {
            _ = EnsureFirstLaunchOverlayAsync();
        }

        _statusTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _statusTimer.Tick += (_, _) =>
        {
            _ = RefreshOverlayStatusAsync();
            _ = RefreshStartupStateFromWindowsAsync();
            RefreshExternalSettings();
        };
        _statusTimer.Start();

        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                _ = RefreshStartupStateFromWindowsAsync();
            }
        };

        Closed += (_, _) =>
        {
            if (_appWindow != null)
            {
                _appWindow.Changed -= OnAppWindowChanged;
            }
            _statusTimer.Stop();
            _saveDebounceTimer.Stop();
            if (_hasPendingSave)
            {
                _hasPendingSave = false;
                SaveCurrentSettings();
            }
        };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC callback, UIntPtr subclassId, UIntPtr referenceData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC callback, UIntPtr subclassId);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, UIntPtr referenceData);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT Reserved;
        public POINT MaxSize;
        public POINT MaxPosition;
        public POINT MinTrackSize;
        public POINT MaxTrackSize;
    }

    private static IntPtr HandleWindowMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr subclassId, UIntPtr referenceData)
    {
        // WinUI also handles sizing messages. Apply our limits after it has
        // supplied its defaults so they cannot replace the minimum.
        IntPtr result = DefSubclassProc(hWnd, message, wParam, lParam);
        if (message == WmGetMinMaxInfo)
        {
            double scale = Math.Max(96u, GetDpiForWindow(hWnd)) / 96.0;
            var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            info.MinTrackSize.X = Math.Max(info.MinTrackSize.X, (int)Math.Ceiling(MinimumWindowWidth * scale));
            info.MinTrackSize.Y = Math.Max(info.MinTrackSize.Y, (int)Math.Ceiling(MinimumWindowHeight * scale));
            Marshal.StructureToPtr(info, lParam, false);
        }
        else if (message == WmNcDestroy)
        {
            RemoveWindowSubclass(hWnd, WindowSubclassCallback, subclassId);
        }

        return result;
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidSizeChange || _isEnforcingMinimumSize ||
            sender.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            return;
        }

        // Programmatic resizing and snapping can bypass WM_GETMINMAXINFO.
        double scale = Math.Max(96u, GetDpiForWindow(WindowNative.GetWindowHandle(this))) / 96.0;
        int width = Math.Max(sender.Size.Width, (int)Math.Ceiling(MinimumWindowWidth * scale));
        int height = Math.Max(sender.Size.Height, (int)Math.Ceiling(MinimumWindowHeight * scale));
        if (width == sender.Size.Width && height == sender.Size.Height) return;

        _isEnforcingMinimumSize = true;
        try
        {
            sender.Resize(new SizeInt32(width, height));
        }
        finally
        {
            _isEnforcingMinimumSize = false;
        }
    }

    private void ConfigureWindowSize()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            Microsoft.UI.WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow appWindow = AppWindow.GetFromWindowId(windowId);
            _appWindow = appWindow;
            appWindow.Changed += OnAppWindowChanged;
            if (!SetWindowSubclass(hwnd, WindowSubclassCallback, (UIntPtr)1, UIntPtr.Zero))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not install minimum window size handling.");
            }
            double scale = Math.Max(96u, GetDpiForWindow(hwnd)) / 96.0;
            appWindow.Resize(new SizeInt32((int)Math.Ceiling(980 * scale), (int)Math.Ceiling(680 * scale)));
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
                const uint IMAGE_ICON = 1;
                const uint LR_LOADFROMFILE = 0x0010;
                const uint WM_SETICON = 0x0080;
                IntPtr hSmall = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                IntPtr hLarge = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                if (hSmall != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, (IntPtr)0, hSmall);
                if (hLarge != IntPtr.Zero) SendMessage(hwnd, WM_SETICON, (IntPtr)1, hLarge);
            }
        }
        catch (Exception ex)
        {
            App.Log($"Window size configuration failed: {ex}");
            throw;
        }
    }

    private void ConfigureSliderRanges()
    {
        HoverHeightSlider.Maximum = 36;
        HoverHeightSlider.Minimum = 12;

        CompactWidthSlider.Maximum = 220;
        CompactWidthSlider.Minimum = 140;

        CompactHeightSlider.Maximum = 44;
        CompactHeightSlider.Minimum = 30;

        CornerRadiusSlider.Maximum = 22;
        CornerRadiusSlider.Minimum = 10;
    }

    private void LoadSettingsIntoUi()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            _settings = SharedSettingsStore.Load();
            _lastSettingsSnapshot = System.Text.Json.JsonSerializer.Serialize(_settings);

            NotchModeCombo.SelectedIndex = _settings.IsNotchAttachedMode ? 0 : 1;
            NotchThemeCombo.SelectedIndex = _settings.NotchTheme switch
            {
                "Light" => 1,
                "SystemTint" => 2,
                "Translucent" => 3,
                _ => 0
            };
            HideMaximizedToggle.IsOn = _settings.HideInMaximizedOrFullScreen;
            RevealHoverToggle.IsOn = _settings.RevealOnWebcamHover;
            HoverHeightSlider.Value = _settings.WebcamHoverHeight;
            HoverHeightValueText.Text = $"{_settings.WebcamHoverHeight:0} px";
            AutoExpandToggle.IsOn = _settings.AutoExpandOnHover;
            LaunchStartupToggle.IsOn = _settings.LaunchOnStartup;

            CompactWidthSlider.Value = _settings.CompactWidth;
            CompactWidthValueText.Text = $"{_settings.CompactWidth:0} px";
            CompactHeightSlider.Value = _settings.CompactHeight;
            CompactHeightValueText.Text = $"{_settings.CompactHeight:0} px";
            CornerRadiusSlider.Value = _settings.CornerRadius;
            CornerRadiusValueText.Text = $"{_settings.CornerRadius:0} px";
            ShowShadowToggle.IsOn = _settings.ShowShadow;
            UseSystemAccentToggle.IsOn = _settings.UseSystemAccent;
            CustomAccentHexBox.Text = _settings.CustomAccentHex;
            CustomAccentPanel.Visibility = _settings.UseSystemAccent ? Visibility.Collapsed : Visibility.Visible;

            ModMediaToggle.IsOn = _settings.EnableMediaAndLyrics;
            ModNotificationsToggle.IsOn = _settings.EnableNotifications;
            ModTimerToggle.IsOn = _settings.EnableTimer;
            ModTransfersToggle.IsOn = _settings.EnableTransfers;
            ModFileCopyToggle.IsOn = _settings.EnableFileCopyProgress;
            ModRecordingToggle.IsOn = _settings.EnableRecordingIndicator;
            ModMonitorToggle.IsOn = _settings.ShowSystemMonitor;
            ModTempToggle.IsOn = _settings.ShowCpuTemperature;
            ModBatteryToggle.IsOn = _settings.EnableBatteryAndPower;
            ModBluetoothToggle.IsOn = _settings.EnableBluetooth;
            ModWifiToggle.IsOn = _settings.EnableWifi;
            ModDragDropToggle.IsOn = _settings.EnableDragDropClipboard;
            ModWeatherToggle.IsOn = _settings.EnableWeatherAndClock;
            ModSystemStatusToggle.IsOn = _settings.EnableSystemStatus;

            WeatherCityBox.Text = _settings.WeatherCity ?? string.Empty;
            WeatherUnitCombo.SelectedIndex = _settings.WeatherUseCelsius ? 0 : 1;

            OverlayPathText.Text = OverlayExePath;
            SettingsPathText.Text = SharedSettingsStore.SettingsFilePath;

            UpdatePreview();
        }
        finally
        {
            _isLoading = prevLoading;
        }
        _ = RefreshStartupStateFromWindowsAsync();
    }

    private bool SaveCurrentSettings(bool applyAccent = false, bool applyWeather = false)
    {
        if (_isLoading) return false;

        _settings.IsNotchAttachedMode = NotchModeCombo.SelectedIndex == 0;
        _settings.NotchTheme = (NotchThemeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Dark";
        _settings.HideInMaximizedOrFullScreen = HideMaximizedToggle.IsOn;
        _settings.RevealOnWebcamHover = RevealHoverToggle.IsOn;
        _settings.WebcamHoverHeight = HoverHeightSlider.Value;
        _settings.AutoExpandOnHover = AutoExpandToggle.IsOn;

        _settings.CompactWidth = CompactWidthSlider.Value;
        _settings.CompactHeight = CompactHeightSlider.Value;
        _settings.CornerRadius = CornerRadiusSlider.Value;
        _settings.ShowShadow = ShowShadowToggle.IsOn;
        _settings.UseSystemAccent = UseSystemAccentToggle.IsOn;
        if (applyAccent) _settings.CustomAccentHex = CustomAccentHexBox.Text.Trim();

        _settings.EnableMediaAndLyrics = ModMediaToggle.IsOn;
        _settings.EnableNotifications = ModNotificationsToggle.IsOn;
        _settings.EnableTimer = ModTimerToggle.IsOn;
        _settings.EnableTransfers = ModTransfersToggle.IsOn;
            _settings.EnableFileCopyProgress = ModFileCopyToggle.IsOn;
            _settings.EnableRecordingIndicator = ModRecordingToggle.IsOn;
        _settings.ShowSystemMonitor = ModMonitorToggle.IsOn;
        _settings.ShowCpuTemperature = ModTempToggle.IsOn;
        _settings.EnableBatteryAndPower = ModBatteryToggle.IsOn;
        _settings.EnableBluetooth = ModBluetoothToggle.IsOn;
        _settings.EnableWifi = ModWifiToggle.IsOn;
        _settings.EnableDragDropClipboard = ModDragDropToggle.IsOn;
        _settings.EnableWeatherAndClock = ModWeatherToggle.IsOn;
        _settings.EnableSystemStatus = ModSystemStatusToggle.IsOn;

        if (applyWeather)
        {
            _settings.WeatherCity = WeatherCityBox.Text?.Trim() ?? string.Empty;
            _settings.WeatherRefreshRequest = DateTime.UtcNow.Ticks;
        }
        _settings.WeatherUseCelsius = WeatherUnitCombo.SelectedIndex == 0;

        if (!SharedSettingsStore.Save(_settings))
        {
            SettingsErrorBar.Message = "Your changes could not be saved. Check access to the settings file and try again.";
            SettingsErrorBar.IsOpen = true;
            return false;
        }
        SettingsErrorBar.IsOpen = false;
        _lastSettingsSnapshot = System.Text.Json.JsonSerializer.Serialize(_settings);
        UpdatePreview();
        return true;
    }

    private void RefreshExternalSettings()
    {
        if (_isLoading || _hasPendingSave || _isStartupBusy) return;
        // Don't replace a location or color the user is currently typing.
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Content.XamlRoot) is TextBox) return;
        if (SharedSettingsStore.TryLoad(out var settings) &&
            System.Text.Json.JsonSerializer.Serialize(settings) != _lastSettingsSnapshot)
            LoadSettingsIntoUi();
    }

    private void ScheduleDebouncedSave()
    {
        if (_isLoading) return;
        _hasPendingSave = true;
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
    }

    private void UpdatePreview()
    {
        bool attached = NotchModeCombo.SelectedIndex == 0;
        double w = CompactWidthSlider.Value;
        double h = CompactHeightSlider.Value;
        double r = CornerRadiusSlider.Value;

        PreviewPill.Width = w;
        PreviewPill.Height = h;
        PreviewClockContent.Visibility = ModWeatherToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        PreviewPill.Margin = attached ? new Thickness(0) : new Thickness(0, 10, 0, 0);
        PreviewPill.CornerRadius = attached ? new CornerRadius(0, 0, r, r) : new CornerRadius(r);
        var accentColor = (!UseSystemAccentToggle.IsOn && TryParseHexColor(_settings.CustomAccentHex, out Color customAccent))
            ? customAccent
            : new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);

        string themeMode = (NotchThemeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? _settings.NotchTheme;
        var ui = new Windows.UI.ViewManagement.UISettings();
        var sysBg = ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
        bool systemIsLight = sysBg.R > 128;

        Color pillBg;
        Color pillBorder;
        bool isDarkSurface;

        switch (themeMode)
        {
            case "Light":
                isDarkSurface = false;
                pillBg = Color.FromArgb(255, 245, 245, 247);
                pillBorder = Color.FromArgb(50, 0, 0, 0);
                break;
            case "SystemTint":
                isDarkSurface = !systemIsLight;
                pillBg = systemIsLight
                    ? Color.FromArgb(255, (byte)(244 * 0.84 + accentColor.R * 0.16), (byte)(245 * 0.84 + accentColor.G * 0.16), (byte)(248 * 0.84 + accentColor.B * 0.16))
                    : Color.FromArgb(255, (byte)(10 + accentColor.R * 0.22), (byte)(10 + accentColor.G * 0.22), (byte)(14 + accentColor.B * 0.22));
                pillBorder = Color.FromArgb(110, accentColor.R, accentColor.G, accentColor.B);
                break;
            case "Translucent":
                isDarkSurface = true;
                pillBg = Color.FromArgb(168, 13, 14, 18);
                pillBorder = Color.FromArgb(88, 255, 255, 255);
                break;
            default:
                isDarkSurface = true;
                pillBg = Color.FromArgb(255, 11, 11, 13);
                pillBorder = Color.FromArgb(64, 255, 255, 255);
                break;
        }

        PreviewPill.Background = new SolidColorBrush(pillBg);
        PreviewTimeText.Foreground = new SolidColorBrush(isDarkSurface ? Colors.White : Color.FromArgb(255, 20, 20, 24));
        PreviewWeatherText.Foreground = new SolidColorBrush(isDarkSurface ? Color.FromArgb(255, 156, 163, 175) : Color.FromArgb(255, 95, 95, 105));
        PreviewPill.BorderThickness = (ShowShadowToggle.IsOn || themeMode == "Light" || themeMode == "Translucent") ? new Thickness(1) : new Thickness(0);
        PreviewPill.BorderBrush = ShowShadowToggle.IsOn || themeMode == "Light" || themeMode == "Translucent"
            ? new SolidColorBrush(pillBorder)
            : new SolidColorBrush(Colors.Transparent);

        CustomAccentPanel.Visibility = UseSystemAccentToggle.IsOn ? Visibility.Collapsed : Visibility.Visible;
        PreviewAccentDot.Fill = new SolidColorBrush(accentColor);
    }

    private static bool TryParseHexColor(string? hex, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6 && uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            color = Color.FromArgb(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }
        return false;
    }

    private async Task RefreshOverlayStatusAsync()
    {
        if (_isServiceBusy || _isStatusRefreshBusy) return;
        _isStatusRefreshBusy = true;
        try
        {
            var status = await _overlay.GetStatusAsync();
            if (!_isServiceBusy) ApplyOverlayStatus(status);
        }
        catch (Exception ex)
        {
            OverlayStatusText.Text = "Status unavailable";
            ShowServiceError(ex.Message);
        }
        finally { _isStatusRefreshBusy = false; }
    }

    private async Task EnsureFirstLaunchOverlayAsync()
    {
        try
        {
            SharedSettingsStore.Save(_settings);
            var status = await _overlay.GetStatusAsync();
            if (!status.ProcessId.HasValue && status.ExecutableExists)
            {
                ApplyOverlayStatus(await _overlay.StartAsync());
            }
        }
        catch (Exception ex)
        {
            App.Log($"EnsureFirstLaunchOverlayAsync: {ex.Message}");
        }
    }

    private void ApplyOverlayStatus(OverlayStatus status)
    {
        bool running = status.ProcessId.HasValue;
        Color color = status.IsReady ? Color.FromArgb(255, 34, 197, 94)
            : running ? Color.FromArgb(255, 245, 158, 11) : Color.FromArgb(255, 239, 68, 68);
        OverlayStatusDot.Fill = new SolidColorBrush(color);
        OverlayStatusText.Text = running
            ? $"{(status.IsReady ? "Running" : "Starting")} (PID {status.ProcessId})"
            : status.ExecutableExists ? "Stopped" : "Overlay executable not found";
        OverlayVisibilityText.Visibility = status.IsReady && status.IsVisible == false ? Visibility.Visible : Visibility.Collapsed;
        StartOverlayButton.IsEnabled = !running && status.ExecutableExists;
        RestartOverlayButton.IsEnabled = running && status.ExecutableExists;
        StopOverlayButton.IsEnabled = running;
    }

    private void ShowServiceError(string message)
    {
        ServiceFeedbackText.Text = message;
        ServiceFeedbackText.Visibility = Visibility.Visible;
    }

    private void SetServiceButtonsBusy(bool busy, string statusMessage)
    {
        _isServiceBusy = busy;
        if (busy)
        {
            StartOverlayButton.IsEnabled = false;
            RestartOverlayButton.IsEnabled = false;
            StopOverlayButton.IsEnabled = false;
            OverlayStatusText.Text = statusMessage;
            OverlayVisibilityText.Visibility = Visibility.Collapsed;
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_isLoading) return;
        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            GeneralPanel.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
            AppearancePanel.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
            ModulesPanel.Visibility = tag == "Modules" ? Visibility.Visible : Visibility.Collapsed;
            AboutPanel.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async void SettingToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        if (ReferenceEquals(sender, LaunchStartupToggle)) await SyncStartupRegistrationAsync();
        else SaveCurrentSettings();
    }

    private async Task RefreshStartupStateFromWindowsAsync()
    {
        if (_isStartupBusy || _isStartupSyncBusy) return;
        _isStartupSyncBusy = true;
        try
        {
            StartupStatus status = await AutoStartService.GetStatusAsync();
            if (!_isStartupBusy)
            {
                ApplyStartupStatusToUi(status);
            }
        }
        finally
        {
            _isStartupSyncBusy = false;
        }
    }

    private void ApplyStartupStatusToUi(StartupStatus status)
    {
        _currentStartupStatus = status;
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            if (status.Kind != StartupStateKind.Unavailable)
            {
                LaunchStartupToggle.IsOn = status.IsEnabled;
            }
            LaunchStartupToggle.IsEnabled = !_isStartupBusy && status.CanToggle;
            LaunchStartupSubtitleText.Text = string.IsNullOrEmpty(status.Message)
                ? DefaultStartupSubtitle
                : status.Message;
            OpenStartupSettingsLink.Visibility = status.Kind == StartupStateKind.DisabledByUser
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        finally
        {
            _isLoading = prevLoading;
        }

        if (status.Kind != StartupStateKind.Unavailable && _settings.LaunchOnStartup != status.IsEnabled)
        {
            _settings.LaunchOnStartup = status.IsEnabled;
            if (SharedSettingsStore.Save(_settings))
            {
                _lastSettingsSnapshot = System.Text.Json.JsonSerializer.Serialize(_settings);
            }
        }
    }

    private async Task SyncStartupRegistrationAsync()
    {
        if (_isStartupBusy) return;
        bool requested = LaunchStartupToggle.IsOn;
        _isStartupBusy = true;
        LaunchStartupToggle.IsEnabled = false;
        ServiceFeedbackText.Visibility = Visibility.Collapsed;
        try
        {
            StartupStatus status = await AutoStartService.SetEnabledAsync(requested);
            if (status.Kind == StartupStateKind.Unavailable)
            {
                throw new InvalidOperationException(status.Message ?? AutoStartService.LastError ?? "Windows could not change startup.");
            }

            ApplyStartupStatusToUi(status);

            if (requested && status.Kind == StartupStateKind.DisabledByUser)
            {
                ShowServiceError(status.Message ?? "Startup was disabled in Windows Settings or Task Manager.");
            }
            else if (status.IsEnabled != requested && !string.IsNullOrEmpty(status.Message))
            {
                ShowServiceError(status.Message);
            }
        }
        catch (Exception ex)
        {
            _isLoading = true;
            LaunchStartupToggle.IsOn = _currentStartupStatus?.IsEnabled ?? _settings.LaunchOnStartup;
            _isLoading = false;
            ShowServiceError("Could not change Windows startup: " + ex.Message);
        }
        finally
        {
            _isStartupBusy = false;
            LaunchStartupToggle.IsEnabled = _currentStartupStatus?.CanToggle ?? false;
        }
    }

    private void NotchModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SaveCurrentSettings();

    private void NotchThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SaveCurrentSettings();

    private void WeatherUnitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => SaveCurrentSettings();

    private void SettingSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isLoading) return;
        HoverHeightValueText.Text = $"{HoverHeightSlider.Value:0} px";
        CompactWidthValueText.Text = $"{CompactWidthSlider.Value:0} px";
        CompactHeightValueText.Text = $"{CompactHeightSlider.Value:0} px";
        CornerRadiusValueText.Text = $"{CornerRadiusSlider.Value:0} px";
        UpdatePreview();
        ScheduleDebouncedSave();
    }

    private void AccentPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            _settings.CustomAccentHex = hex;
            CustomAccentHexBox.Text = hex;
            UseSystemAccentToggle.IsOn = false;
            if (!SaveCurrentSettings(applyAccent: true)) return;
            ShowFeedback(AccentFeedbackText, $"Applied preset {hex}");
        }
    }

    private void ApplyAccentButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = CustomAccentHexBox.Text?.Trim() ?? string.Empty;
        if (!TryParseHexColor(raw, out _))
        {
            ShowFeedback(AccentFeedbackText, "Enter a valid 6-digit hex color (e.g. #A3E635)");
            return;
        }

        if (!raw.StartsWith("#"))
        {
            CustomAccentHexBox.Text = "#" + raw;
        }

        _settings.CustomAccentHex = raw.StartsWith("#") ? raw : "#" + raw;
        UseSystemAccentToggle.IsOn = false;
        if (!SaveCurrentSettings(applyAccent: true)) return;
        ShowFeedback(AccentFeedbackText, $"Applied {_settings.CustomAccentHex}");
    }

    private void SaveWeatherButton_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveCurrentSettings(applyWeather: true)) return;
        string city = string.IsNullOrWhiteSpace(WeatherCityBox.Text) ? "Auto-detect" : WeatherCityBox.Text.Trim();
        ShowFeedback(WeatherFeedbackText, _settings.EnableWeatherAndClock
            ? $"Saved ({city}). The notch refreshes weather while running."
            : $"Saved ({city}). Turn on Idle Clock & Weather to show it on the notch.");
    }

    private void EnableAllModules_Click(object sender, RoutedEventArgs e)
    {
        _isLoading = true;
        try
        {
            foreach (var toggle in new[] { ModMediaToggle, ModNotificationsToggle, ModTimerToggle, ModTransfersToggle, ModFileCopyToggle, ModRecordingToggle, ModMonitorToggle, ModTempToggle, ModBatteryToggle, ModBluetoothToggle, ModWifiToggle, ModDragDropToggle, ModWeatherToggle,
                ModSystemStatusToggle })
                toggle.IsOn = true;
        }
        finally { _isLoading = false; }
        SaveCurrentSettings();
    }

    private async void StartOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOverlayCommandAsync("Starting notch…", () => _overlay.StartAsync());
    }

    private async void StopOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOverlayCommandAsync("Stopping notch…", () => _overlay.StopAsync());
    }

    private async void RestartOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        await RunOverlayCommandAsync("Restarting notch…", () => _overlay.RestartAsync());
    }

    private async Task RunOverlayCommandAsync(string message, Func<Task<OverlayStatus>> command)
    {
        if (_isServiceBusy) return;
        SetServiceButtonsBusy(true, message);
        ServiceFeedbackText.Visibility = Visibility.Collapsed;
        try
        {
            var status = await command();
            App.Log($"Overlay command completed: ready={status.IsReady}, PID={status.ProcessId}");
            ApplyOverlayStatus(status);
        }
        catch (Exception ex)
        {
            App.Log($"Overlay command failed: {ex.Message}");
            ShowServiceError(ex.Message);
        }
        finally { _isServiceBusy = false; }
        await RefreshOverlayStatusAsync();
    }

    private void OpenLogsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SharedSettingsStore.SettingsDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", SharedSettingsStore.SettingsDirectory) { UseShellExecute = true });
        }
        catch { }
    }

    private void ResetDefaultsButton_Click(object sender, RoutedEventArgs e)
    {
        _saveDebounceTimer.Stop();
        _hasPendingSave = false;
        var defaults = new IslandSettings();
        if (PackageIdentityHelper.IsPackaged && _currentStartupStatus.HasValue)
        {
            defaults.LaunchOnStartup = _currentStartupStatus.Value.IsEnabled;
        }
        if (!SharedSettingsStore.Save(defaults))
        {
            ShowFeedback(ToolsFeedbackText, "Could not save defaults; check access to the settings file");
            return;
        }
        LoadSettingsIntoUi();
        ShowFeedback(ToolsFeedbackText, "All settings reset to defaults");
    }

    private async void ShowFeedback(TextBlock target, string message)
    {
        target.Text = message;
        target.Visibility = Visibility.Visible;
        await Task.Delay(2500);
        if (target.Text == message)
        {
            target.Visibility = Visibility.Collapsed;
        }
    }
}
