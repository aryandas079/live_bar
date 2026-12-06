using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using WindowsLive.Controls;
using WindowsLive.Models;
using WindowsLive.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace WindowsLive;

[ComImport]
[Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDataTransferManagerInterop
{
    IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
    void ShowShareUIForWindow([In] IntPtr appWindow);
}

public partial class MainWindow : Window
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint GwOwner = 4;
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    private delegate bool EnumWindowsCallback(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll")]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint pt);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref NativeMonitorInfo info);

    private readonly MediaManager _mediaManager;
    private readonly VolumeManager _volumeManager;
    private readonly PowerManagerService _powerService;
    private readonly ThemeService _themeService;
    private readonly SettingsService _settingsService;
    private readonly AppStateTracker _appStateTracker;
    private readonly FocusTimerService _focusService;
    private readonly ClipboardWatcherService _clipboardService;
    private readonly NotificationWatcherService _notificationService;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _autoCollapseTimer;
    private readonly DispatcherTimer _chargingAlertTimer;
    private readonly DispatcherTimer _notificationAlertTimer;
    private readonly DispatcherTimer _unlockAlertTimer;
    private readonly DispatcherTimer _topMostTimer;
    private readonly DispatcherTimer _webcamHoverTimer;
    private readonly DispatcherTimer _timerHoverExitTimer;
    private readonly LyricsService _lyricsService;
    private bool _isHoverRevealed = false;
    private bool _isDockHiding = false;
    private int _webcamHoverConsecutiveHits = 0;
    private DateTime? _obscuredHoverLeaveSinceUtc = null;
    private bool IsWindowMaximizedOrFullScreen =>
        (_settingsService?.Current.HideInMaximizedOrFullScreen ?? true) &&
        (_appStateTracker?.IsMaximizedOrFullScreen ?? false);
    private bool CanAutoShowDock => !IsWindowMaximizedOrFullScreen || _isHoverRevealed;
    private const double ExpandedLyricsWidth = 450.0;
    private const double ExpandedLyricsHeight = 94.0;

    private IslandCategory _activeCategory = IslandCategory.MediaPlayback;
    private bool _isExpanded = false;
    private bool _expandedByHover;
    private bool _isPinned = false;
    private bool _isNotchMode = true;
    private bool _isDraggingSlider = false;

    private const double CompactDefaultWidth = 160.0;
    private const double CompactMediaWidth = 240.0;
    private const double CompactWifiWidth = 250.0;
    private const double CompactChargingWidth = 260.0;
    private const double CompactNotificationWidth = 220.0;
    private const double CompactUnlockWidth = 210.0;
    private const double CompactSilentRingWidth = 240.0;
    private const double CompactDndWidth = 260.0;
    private const double CompactNightModeWidth = 240.0;
    private const double CompactAlarmWidth = 130.0;
    private const double CompactBluetoothWidth = 230.0;
    private const double CompactIncomingCallWidth = 260.0;
    private const double ExpandedBluetoothWidth = 450.0;
    private const double ExpandedBluetoothHeight = 68.0;
    private const double CompactPowerEfficiencyWidth = 250.0;
    private const double CompactPowerBalancedWidth = 200.0;
    private const double CompactPowerPerformanceWidth = 235.0;
    private const double CompactTimerWidth = 240.0;
    private const double CompactRecordingWidth = 210.0;
    private const double CompactScreenRecordingWidth = CompactDefaultWidth;
    private const double CompactSplitLeadingWidth = CompactMediaWidth;
    private const double DetachedBubbleWidth = 78.0;
    private const double DetachedBubbleGap = 16.0;
    private const double ActivityIndicatorBlinkIntervalMs = 1000.0;
    private const double CompactHeight = 36.0;
    private const double ActivityHoverHeight = 82.0;
    private const double VoiceRecordingHoverWidth = 430.0;
    private const double TimerHoverWidth = 260.0;
    private const double AlarmHoverWidth = 260.0;
    private const double ExpandedWidth = 460.0;
    private const double ExpandedHeight = 86.0;
    private static readonly TimeSpan HoverExitGracePeriod = TimeSpan.FromMilliseconds(95);
    private static readonly TimeSpan DockResizeDuration = TimeSpan.FromMilliseconds(240);
    private static readonly TimeSpan DockContentFadeDuration = TimeSpan.FromMilliseconds(120);

    private bool _isExplicitExit = false;
    private uint _msgTaskbarCreated = 0;

    private bool _isChargingAlertActive = false;
    private bool _isNotificationAlertActive = false;
    private bool _isIncomingCallActive = false;
    private IslandNotification? _currentIncomingCall = null;
    private readonly DispatcherTimer _incomingCallAlertTimer;
    private bool _isUnlockAlertActive = false;
    private bool _isSilentRingAlertActive = false;
    private bool _isDndAlertActive = false;
    private bool _isNightModeAlertActive = false;
    private bool _isAlarmActive = false;
    private bool IsAlarmActive => (_settingsService?.Current.EnableTimersAndAlarms ?? true) &&
        (_isAlarmActive || (_alarmService?.IsSnoozed ?? false));
    private bool _isBluetoothAlertActive = false;
    private bool _isWifiConnected = false;
    private bool _isHotspotActive = false;
    private int _lastHotspotClientCount = 0;
    private string? _lastWifiNetworkName = null;
    private bool _hasObservedInitialWifiState = false;
    private bool _isWifiAnimationActive = false;
    private BluetoothDeviceInfo? _activeBluetoothDevice = null;
    private bool _isPowerModeAlertActive = false;
    private WindowsPowerMode _activePowerMode = WindowsPowerMode.Balanced;
    private IslandNotification? _currentNotification = null;

    private readonly DispatcherTimer _silentRingAlertTimer;
    private readonly DispatcherTimer _dndAlertTimer;
    private readonly DispatcherTimer _nightModeAlertTimer;
    private readonly DispatcherTimer _bluetoothAlertTimer;
    private readonly DispatcherTimer _bluetoothHoverCollapseTimer;
    private readonly DispatcherTimer _powerModeAlertTimer;
    private readonly DispatcherTimer _wifiAlertTimer;
    private readonly DispatcherTimer _dragDropFeedbackTimer;
    private readonly DispatcherTimer _clipboardFeedbackTimer;
    private bool _isWifiAlertActive = false;
    private bool _isDragActive = false;
    private bool _isDropFeedbackActive = false;
    private bool IsFeedbackSurfaceActive => _isDragActive || _isDropFeedbackActive;
    private readonly FocusAssistWatcherService _focusAssistService;
    private readonly NightLightWatcherService _nightLightService;
    private readonly AlarmService _alarmService;
    private readonly BluetoothWatcherService _bluetoothService;
    private readonly WifiActivityService _wifiService;
    private readonly PowerModeWatcherService _powerModeService;
    private readonly PrivacyIndicatorService _privacyService;
    private readonly WindowsClockWatcherService _windowsClockService;
    private readonly VoiceRecordingService _voiceRecordingService;
    private readonly ScreenRecordingService _screenRecordingService;
    private readonly WeatherService _weatherService;
    private bool _isPrivacyIndicatorActive = false;
    private bool _lastMuteState = false;
    private bool _muteStateInitialized = false;

    private bool IsVoiceRecordingActive => (_settingsService?.Current.EnableRecordingIndicators ?? true) && (_voiceRecordingService?.IsRecording ?? false);
    private bool IsScreenRecordingActive => (_settingsService?.Current.EnableRecordingIndicators ?? true) && (_screenRecordingService?.IsRecording ?? false);
    private bool IsRecordingActivityActive => IsVoiceRecordingActive || IsScreenRecordingActive;
    // Wi-Fi and hotspot are persistent background activities. The alert flag only
    // controls the initial glimpse animation; it must never erase the active state.
    private bool IsWifiActivityActive => (_settingsService?.Current.EnableWifi ?? true) && (_isWifiConnected || _isHotspotActive);

    private bool IsAnyTimerActive =>
        (_settingsService?.Current.EnableTimersAndAlarms ?? true) &&
        (_focusService.IsRunning ||
         _focusService.Remaining.TotalSeconds > 0 ||
         _windowsClockService.HasActiveTimer);

    private bool ShowRecordingDotWithMedia =>
        IsMusicActive && IsRecordingActivityActive && !(_voiceRecordingService?.IsCallActive ?? false);

    // A song stays active in the dock while playing OR paused until the media app or browser tab is closed
    private bool IsMusicActive =>
        (_settingsService?.Current.EnableMediaAndLyrics ?? true) &&
        _mediaManager?.CurrentTrack != null &&
        _mediaManager.CurrentTrack.HasMedia &&
        !string.IsNullOrWhiteSpace(_mediaManager.CurrentTrack.Title) &&
        !_mediaManager.CurrentTrack.Title.Equals("No Media Playing", StringComparison.OrdinalIgnoreCase) &&
        !_mediaManager.CurrentTrack.Title.Equals("Connecting…", StringComparison.OrdinalIgnoreCase);

    private bool IsMusicPlaying =>
        _mediaManager?.CurrentTrack?.IsPlaying ?? false;

    private bool IsSplitActive => false;

    private int ActiveRunningTasksCount
    {
        get
        {
            int count = 0;
            if (IsMusicActive) count++;
            if (IsAnyTimerActive) count++;
            if (IsVoiceRecordingActive) count++;
            if (IsScreenRecordingActive) count++;
            return count;
        }
    }

    private bool HasActiveContent =>
        IsAlarmActive ||
        _isBluetoothAlertActive ||
        _isPowerModeAlertActive ||
        _isUnlockAlertActive ||
        _isSilentRingAlertActive ||
        _isDndAlertActive ||
        _isNightModeAlertActive ||
        IsScreenRecordingActive ||
        IsVoiceRecordingActive ||
        IsAnyTimerActive ||
        IsMusicActive ||
        IsWifiActivityActive ||
        _isChargingAlertActive ||
        _isNotificationAlertActive ||
        _isIncomingCallActive ||
        (_isPrivacyIndicatorActive && CanAutoShowDock);

    private bool HasActiveAlert =>
        _isWifiAlertActive ||
        _isPowerModeAlertActive ||
        _isNotificationAlertActive ||
        _isIncomingCallActive ||
        _isBluetoothAlertActive ||
        IsAlarmActive ||
        _isUnlockAlertActive ||
        _isSilentRingAlertActive ||
        _isDndAlertActive ||
        _isNightModeAlertActive ||
        _isChargingAlertActive ||
        (_isPrivacyIndicatorActive && CanAutoShowDock);

    private bool _isCameraActive = false;
    private bool _isMicrophoneActive = false;

    private double PrivacyIndicatorExtraWidth
    {
        get
        {
            if (!_isPrivacyIndicatorActive) return 0.0;
            if (_isCameraActive && _isMicrophoneActive) return 30.0;
            return 18.0;
        }
    }

    private double CurrentCompactHeight
    {
        get
        {
            double height = _settingsService?.Current.CompactHeight ?? CompactHeight;
            return IsAlarmActive && _isAlarmHovered ? Math.Max(height, 42.0) : height;
        }
    }

    private double CurrentCompactWidth
    {
        get
        {
            double baseWidth;
            if (_isIncomingCallActive)
            {
                string caller = _currentIncomingCall?.Title ?? _currentIncomingCall?.AppName ?? "Call";
                baseWidth = Math.Clamp(150.0 + (caller.Length * 8.0), 200.0, 280.0);
            }
            else if (IsAlarmActive)
            {
                baseWidth = _isAlarmHovered || _alarmService.IsSnoozed ? AlarmHoverWidth : CompactAlarmWidth;
            }
            else if (_isUnlockAlertActive)
            {
                baseWidth = CompactUnlockWidth;
            }
            else if (_isSilentRingAlertActive)
            {
                baseWidth = CompactSilentBadge.Visibility == Visibility.Visible ? 190.0 : 170.0;
            }
            else if (_isChargingAlertActive)
            {
                baseWidth = 225.0;
            }
            else if (_isPowerModeAlertActive)
            {
                baseWidth = _activePowerMode switch
                {
                    WindowsPowerMode.BestPowerEfficiency => 250.0,
                    WindowsPowerMode.BestPerformance => 220.0,
                    _ => 170.0
                };
            }
            else if (_isDndAlertActive)
            {
                baseWidth = CompactDndText.Text.Length > 9 ? 220.0 : 190.0;
            }
            else if (_isNightModeAlertActive)
            {
                baseWidth = 215.0;
            }
            else if (_isBluetoothAlertActive)
            {
                string dev = _activeBluetoothDevice?.Name ?? "Bluetooth";
                baseWidth = Math.Clamp(140.0 + (dev.Length * 8.0), 190.0, 275.0);
            }
            else if (_isWifiAlertActive && IsWifiActivityActive)
            {
                if (_isHotspotActive)
                {
                    baseWidth = 172.0;
                }
                else
                {
                    string net = CompactWifiStatusText.Text ?? "Wi-Fi";
                    baseWidth = Math.Clamp(140.0 + (net.Length * 8.0), 185.0, 270.0);
                }
            }
            else if (_isNotificationAlertActive && _currentNotification != null)
            {
                baseWidth = CompactNotificationWidth;
            }
            else if (IsAnyTimerActive)
            {
                baseWidth = (_isTimerHovered || IsDisplayedTimerPaused || _timerCommandPending) ? TimerHoverWidth : 185.0;
            }
            else if (IsScreenRecordingActive)
            {
                baseWidth = _screenRecordingService?.IsPaused == true ? 215.0 : 195.0;
            }
            else if (IsVoiceRecordingActive)
            {
                baseWidth = (_voiceRecordingService?.IsPaused == true || _isVoiceRecHovered) ? 268.0 : 185.0;
            }
            else if (IsMusicActive)
            {
                baseWidth = CompactMediaWidth;
                if (ShowRecordingDotWithMedia && !_isPrivacyIndicatorActive)
                {
                    baseWidth += 18.0;
                }
            }
            else if (_isPrivacyIndicatorActive && (_settingsService?.Current.EnablePrivacyDots ?? true))
            {
                baseWidth = CompactDefaultWidth + 10.0;
            }
            else
            {
                baseWidth = CompactDefaultWidth;
            }

            // Keep the activity's space requirements, while applying the user's
            // compact-width adjustment to every activity as well as the idle notch.
            return Math.Max(120.0, baseWidth +
                (_settingsService?.Current.CompactWidth ?? CompactDefaultWidth) - CompactDefaultWidth) + PrivacyIndicatorExtraWidth;
        }
    }

    public MainWindow()
    {
        App.Log("MainWindow constructor started");
        try
        {
            InitializeComponent();
            App.Log("MainWindow InitializeComponent finished");

            App.Log("Initializing ThemeService & SettingsService...");
            AutoStartService.Log = App.Log;
            _themeService = new ThemeService();
            _themeService.ThemeChanged += OnThemeChanged;
            _settingsService = new SettingsService(Dispatcher);
            _settingsService.SettingsChanged += OnSettingsChanged;
            ApplyThemeResources();

            App.Log("Initializing AppStateTracker...");
            _appStateTracker = new AppStateTracker();
            _appStateTracker.StateChanged += OnForegroundAppStateChanged;

            App.Log("Initializing MediaManager & VolumeManager...");
            _mediaManager = new MediaManager(Dispatcher);
            _volumeManager = new VolumeManager();
            _powerService = new PowerManagerService();
            _focusService = new FocusTimerService();
            _clipboardService = new ClipboardWatcherService();
            _notificationService = new NotificationWatcherService();
            _focusAssistService = new FocusAssistWatcherService();
            _nightLightService = new NightLightWatcherService();
            _alarmService = new AlarmService();
            _bluetoothService = new BluetoothWatcherService();
            _wifiService = new WifiActivityService();
            _windowsClockService = new WindowsClockWatcherService();
            _voiceRecordingService = new VoiceRecordingService();
            _screenRecordingService = new ScreenRecordingService();

            App.Log("Hooking service events...");
            _mediaManager.TrackChanged += OnTrackChanged;
            _volumeManager.VolumeChanged += OnVolumeChanged;
            _powerService.PowerStatusChanged += OnPowerStatusChanged;
            _powerService.ChargingConnected += OnChargingConnected;
            _powerService.BatteryAlert += OnBatteryAlert;
            _focusService.Tick += OnFocusTimerTick;
            _clipboardService.ClipboardTextChanged += OnClipboardTextChanged;
            _notificationService.NotificationReceived += OnNotificationReceived;
            _notificationService.NotificationsChanged += OnNotificationsChanged;
            _focusAssistService.FocusAssistChanged += OnFocusAssistChanged;
            _nightLightService.NightModeChanged += OnNightModeChanged;
            _alarmService.AlarmStateChanged += OnAlarmStateChanged;
            _alarmService.SnoozeStarted += OnAlarmSnoozeStarted;
            _alarmService.SnoozeTick += OnAlarmSnoozeTick;
            _bluetoothService.DeviceConnected += OnBluetoothDeviceConnected;
            _bluetoothService.DeviceDisconnected += OnBluetoothDeviceDisconnected;
            _wifiService.StateChanged += OnWifiActivityStateChanged;
            _powerModeService = new PowerModeWatcherService();
            _powerModeService.PowerModeChanged += OnPowerModeChanged;
            _privacyService = new PrivacyIndicatorService();
            _privacyService.PrivacyStateChanged += OnPrivacyStateChanged;
            _windowsClockService.TimerStateChanged += OnWindowsClockTimerChanged;
            _voiceRecordingService.RecordingStateChanged += OnVoiceRecordingStateChanged;
            _voiceRecordingService.RecordingStateChanged += info => _privacyService.SetWasapiMicState(info.IsRecording);
            _voiceRecordingService.AnyCaptureStreamChanged += isActive => _privacyService.SetWasapiMicState(isActive);
            _screenRecordingService.RecordingStateChanged += OnScreenRecordingStateChanged;
            _weatherService = new WeatherService();
            _weatherService.WeatherUpdated += OnWeatherUpdated;

            // Launch heavy background watchers in parallel so window renders instantly without delay
            Task.Run(() =>
            {
                try
                {
                    _focusAssistService.Start();
                    _nightLightService.Start();
                    _bluetoothService.Start();
                    _powerModeService.Start();
                    _privacyService.Start();
                    _windowsClockService.Start();
                    _voiceRecordingService.Start();
                    _screenRecordingService.Start();
                    SetupBluetoothTestTriggerWatcher();
                    App.Log("All background services started asynchronously in parallel.");
                }
                catch (Exception ex)
                {
                    App.Log($"Error starting background services: {ex.Message}");
                }
            });

            App.Log("Initializing LyricsService...");
            _lyricsService = new LyricsService(Dispatcher);
            _lyricsService.ActiveLineChanged += OnLyricsActiveLineChanged;
            _lyricsService.LyricsAvailabilityChanged += OnLyricsAvailabilityChanged;
            _lyricsService.SetPlaybackProviders(
                () => _mediaManager?.GetLivePosition() ?? TimeSpan.Zero,
                () => _mediaManager?.CurrentTrack?.IsPlaying ?? false
            );

            App.Log("All services started in constructor.");

            _clockTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _clockTimer.Tick += (s, e) => UpdateClock();
            _clockTimer.Start();

            _notificationAlertTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _notificationAlertTimer.Tick += (s, e) =>
            {
                _notificationAlertTimer.Stop();
                if (_isExpanded && _activeCategory == IslandCategory.AppNotification && IsPointerOverDock)
                {
                    _notificationAlertTimer.Start();
                    return;
                }

                // Disappear after exactly 5s once shown
                _isNotificationAlertActive = false;
                if (_currentNotification != null)
                {
                    _notificationService.Dismiss(_currentNotification.Id);
                    _currentNotification = null;
                }

                // If currently showing notification category, switch active category to whatever background task is live
                if (_activeCategory == IslandCategory.AppNotification)
                {
                    if (IsScreenRecordingActive) _activeCategory = IslandCategory.ScreenRecording;
                    else if (IsVoiceRecordingActive) _activeCategory = IslandCategory.VoiceRecording;
                    else if (IsAnyTimerActive) _activeCategory = IslandCategory.FocusTimer;
                    else if (IsMusicActive) _activeCategory = IslandCategory.MediaPlayback;
                    else _activeCategory = IslandCategory.MediaPlayback;
                }

                if (_isExpanded)
                {
                    CollapseDock();
                }
                else
                {
                    UpdateCompactViewVisibility();
                }
            };

            _incomingCallAlertTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30.0) // Standard ringing timeout before auto-dismiss
            };
            _incomingCallAlertTimer.Tick += (s, e) =>
            {
                _incomingCallAlertTimer.Stop();
                DismissIncomingCall(userAction: false);
            };

            _autoCollapseTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = HoverExitGracePeriod
            };
            _autoCollapseTimer.Tick += (s, e) =>
            {
                _autoCollapseTimer.Stop();
                if (CanAutoCollapse && !IsPointerOverDock)
                {
                    CollapseDock();
                }
            };

            _timerHoverExitTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(130)
            };
            _timerHoverExitTimer.Tick += (_, _) =>
            {
                _timerHoverExitTimer.Stop();
                if (!IsPointerOverDock || !CompactLiveTimerView.IsVisible) SetTimerHover(false);
            };

            _chargingAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _chargingAlertTimer.Tick += (s, e) =>
            {
                _chargingAlertTimer.Stop();
                if (_isChargingAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isChargingAlertActive = false;
                        CompactChargingView.BeginAnimation(OpacityProperty, null);
                        CompactChargingView.Opacity = 1.0;
                        CompactChargingView.Visibility = Visibility.Collapsed;

                        // Restore shadow effect from charging glow
                        IslandShadowEffect.Color = _themeService.IsDarkTheme ? Colors.Black : Color.FromArgb(255, 60, 60, 70);
                        IslandShadowEffect.Opacity = _themeService.IsDarkTheme ? 0.55 : 0.25;
                        IslandShadowEffect.BlurRadius = _themeService.IsDarkTheme ? 22 : 18;

                        UpdateCompactViewVisibility();
                    };
                    CompactChargingView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _unlockAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _unlockAlertTimer.Tick += (s, e) =>
            {
                _unlockAlertTimer.Stop();
                if (_isUnlockAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(180));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isUnlockAlertActive = false;
                        CompactUnlockView.BeginAnimation(OpacityProperty, null);
                        CompactUnlockView.Opacity = 1.0;
                        CompactUnlockView.Visibility = Visibility.Collapsed;
                        UpdateCompactViewVisibility();
                    };
                    CompactUnlockView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _silentRingAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _silentRingAlertTimer.Tick += (s, e) =>
            {
                _silentRingAlertTimer.Stop();
                if (_isSilentRingAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isSilentRingAlertActive = false;
                        CompactSilentRingView.BeginAnimation(OpacityProperty, null);
                        CompactSilentRingView.Opacity = 1.0;
                        CompactSilentRingView.Visibility = Visibility.Collapsed;
                        UpdateCompactViewVisibility();
                    };
                    CompactSilentRingView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _dndAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _dndAlertTimer.Tick += (s, e) =>
            {
                _dndAlertTimer.Stop();
                if (_isDndAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isDndAlertActive = false;
                        CompactDndView.BeginAnimation(OpacityProperty, null);
                        CompactDndView.Opacity = 1.0;
                        CompactDndView.Visibility = Visibility.Collapsed;
                        UpdateCompactViewVisibility();
                    };
                    CompactDndView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _nightModeAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _nightModeAlertTimer.Tick += (s, e) =>
            {
                _nightModeAlertTimer.Stop();
                if (_isNightModeAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isNightModeAlertActive = false;
                        CompactNightModeView.BeginAnimation(OpacityProperty, null);
                        CompactNightModeView.Opacity = 1.0;
                        CompactNightModeView.Visibility = Visibility.Collapsed;
                        UpdateCompactViewVisibility();
                    };
                    CompactNightModeView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _bluetoothAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _bluetoothAlertTimer.Tick += (s, e) =>
            {
                _bluetoothAlertTimer.Stop();
                if (_isBluetoothAlertActive && !_isExpanded)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isBluetoothAlertActive = false;
                        _activeBluetoothDevice = null;
                        CompactBluetoothView.BeginAnimation(OpacityProperty, null);
                        CompactBluetoothView.Opacity = 1.0;
                        CompactBluetoothView.Visibility = Visibility.Collapsed;
                        UpdateCompactViewVisibility();
                    };
                    CompactBluetoothView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _bluetoothHoverCollapseTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = HoverExitGracePeriod
            };
            _bluetoothHoverCollapseTimer.Tick += (s, e) =>
            {
                _bluetoothHoverCollapseTimer.Stop();
                if (CanAutoCollapse && !IsPointerOverDock && _activeCategory == IslandCategory.BluetoothDevice)
                {
                    CollapseDock();
                }
            };

            _powerModeAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _powerModeAlertTimer.Tick += (s, e) =>
            {
                _powerModeAlertTimer.Stop();
                if (_isPowerModeAlertActive)
                {
                    var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                    fadeOut.Completed += (s2, e2) =>
                    {
                        _isPowerModeAlertActive = false;
                        CompactPowerModeView.BeginAnimation(OpacityProperty, null);
                        CompactPowerModeView.Opacity = 1.0;
                        CompactPowerModeView.Visibility = Visibility.Collapsed;
                        // Restore island shadow
                        IslandShadowEffect.Color = _themeService.IsDarkTheme ? Colors.Black : Color.FromArgb(255, 60, 60, 70);
                        IslandShadowEffect.Opacity = _themeService.IsDarkTheme ? 0.55 : 0.25;
                        IslandShadowEffect.BlurRadius = _themeService.IsDarkTheme ? 22 : 18;
                        UpdateCompactViewVisibility();
                    };
                    CompactPowerModeView.BeginAnimation(OpacityProperty, fadeOut);
                }
            };

            _dragDropFeedbackTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2.0)
            };
            _dragDropFeedbackTimer.Tick += (s, e) =>
            {
                _dragDropFeedbackTimer.Stop();
                ResetDragDropState();
            };

            _clipboardFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _clipboardFeedbackTimer.Tick += (_, _) =>
            {
                _clipboardFeedbackTimer.Stop();
                UpdateCompactViewVisibility();
            };

            _wifiAlertTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromSeconds(5.0)
            };
            _wifiAlertTimer.Tick += (s, e) =>
            {
                DismissWifiAlert();
            };

            // Listen for Windows device unlock, power mode (sleep/wake), and display settings change events
            Microsoft.Win32.SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;

            // Aggressive Topmost Enforcement: keeps dock stubbornly above all other windows
            _topMostTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(800)
            };
            _topMostTimer.Tick += (s, e) =>
            {
                WindowHelper.EnsureTopMost(this);
            };
            _topMostTimer.Start();

            _webcamHoverTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(25)
            };
            _webcamHoverTimer.Tick += (s, e) => EvaluateWebcamHoverVisibility();

            Deactivated += (s, e) =>
            {
                WindowHelper.EnsureTopMost(this);
            };

            SourceInitialized += (s, e) =>
            {
                App.Log("MainWindow SourceInitialized");
                WindowHelper.MakeToolWindow(this);
                _msgTaskbarCreated = WindowHelper.RegisterWindowMessage("TaskbarCreated");
            };
            Loaded += OnLoaded;
            Closing += (s, e) =>
            {
                if (!_isExplicitExit)
                {
                    e.Cancel = true;
                    CollapseDock();
                    App.Log("MainWindow Closing prevented - dock continues running persistently in background");
                }
                else
                {
                    App.Log($"MainWindow Closing: Cancel={e.Cancel}");
                }
            };
            Closed += (s, e) =>
            {
                _settingsService.Dispose();
                App.Log("MainWindow Closed");
            };
            PositionWindow();

            IslandContainer.MouseEnter += OnIslandMouseEnter;
            IslandContainer.MouseLeave += OnIslandMouseLeave;
            IslandContainer.MouseDown += OnIslandMouseDown;
            KeyDown += MainWindow_KeyDown;
            App.Log("MainWindow constructor finished");
        }
        catch (Exception ex)
        {
            App.Log($"FATAL EXCEPTION in MainWindow constructor: {ex}");
            throw;
        }
    }

    private void OnForegroundAppStateChanged(ForegroundAppState state)
    {
        Dispatcher.Invoke(() =>
        {
            App.Log($"ForegroundAppState changed: {state}");
            TopEdgeHotspot.Visibility = Visibility.Collapsed;

            if (_settingsService.Current.HideInMaximizedOrFullScreen &&
                state is ForegroundAppState.Maximized or ForegroundAppState.FullScreen)
            {
                _webcamHoverTimer.Start();
                if (IsCursorCurrentlyInWebcamHoverRegion() || (_isHoverRevealed && IsHoverRevealLocked()))
                {
                    _isHoverRevealed = true;
                    _obscuredHoverLeaveSinceUtc = null;
                    ShowDockCore();
                }
                else
                {
                    _isHoverRevealed = false;
                    _webcamHoverConsecutiveHits = 0;
                    _obscuredHoverLeaveSinceUtc = null;
                    if (state == ForegroundAppState.FullScreen)
                    {
                        HideDockImmediate();
                    }
                    else
                    {
                        HideDockSmooth();
                    }
                }
            }
            else
            {
                _webcamHoverTimer.Stop();
                _isHoverRevealed = false;
                _webcamHoverConsecutiveHits = 0;
                _obscuredHoverLeaveSinceUtc = null;
                ShowDockSmooth();
            }
        });
    }

    private void TopEdgeHotspot_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_settingsService.Current.RevealOnWebcamHover) return;
        _isHoverRevealed = true;
        _obscuredHoverLeaveSinceUtc = null;
        ShowDockCore();
    }

    private bool TryGetCursorWindowPoint(out Point windowPoint)
    {
        windowPoint = default;
        if (!GetCursorPos(out NativePoint pt)) return false;

        try
        {
            if (PresentationSource.FromVisual(this) == null) return false;
            windowPoint = PointFromScreen(new Point(pt.X, pt.Y));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool IsInWebcamHoverZone(Point winPt)
    {
        if (_settingsService?.Current.RevealOnWebcamHover == false) return false;
        double centerX = Width / 2.0;
        double halfHoverWidth = Math.Max(95.0, CurrentCompactWidth / 2.0 + 8.0);
        double hoverHeight = Math.Clamp(_settingsService?.Current.WebcamHoverHeight ?? 22.0, 8.0, 40.0) /
            VisualTreeHelper.GetDpi(this).DpiScaleY;
        double topOffset = _isNotchMode ? 0.0 : 8.0;
        return winPt.X >= (centerX - halfHoverWidth) &&
               winPt.X <= (centerX + halfHoverWidth) &&
               winPt.Y >= -topOffset - 2.0 &&
               winPt.Y <= hoverHeight - topOffset;
    }

    private bool IsCursorCurrentlyInWebcamHoverRegion()
    {
        return TryGetCursorWindowPoint(out Point winPt) && IsInWebcamHoverZone(winPt);
    }

    private bool IsCursorOverVisibleDock(Point winPt)
    {
        if (IsPointerOverDock) return true;
        if (IslandContainer.Visibility != Visibility.Visible) return false;

        double actualW = IslandContainer.ActualWidth > 0 ? IslandContainer.ActualWidth : IslandContainer.Width;
        double actualH = IslandContainer.ActualHeight > 0 ? IslandContainer.ActualHeight : IslandContainer.Height;
        if (actualW <= 0 || actualH <= 0) return false;

        Point islandOrigin = IslandContainer.TranslatePoint(new Point(0, 0), this);
        Rect islandBounds = new Rect(
            islandOrigin.X - 6.0,
            Math.Min(0.0, islandOrigin.Y - 2.0),
            actualW + 12.0,
            actualH + 8.0);
        return islandBounds.Contains(winPt);
    }

    private bool IsHoverRevealLocked() =>
        _isPinned ||
        _isDraggingSlider ||
        IsFeedbackSurfaceActive ||
        _activeCategory == IslandCategory.LiveLyrics ||
        (_activeCategory == IslandCategory.IdleClockWeather && IdleWeatherSettingsPanel.Visibility == Visibility.Visible);

    private void EvaluateWebcamHoverVisibility()
    {
        if (!IsWindowMaximizedOrFullScreen)
        {
            _webcamHoverTimer.Stop();
            _isHoverRevealed = false;
            _webcamHoverConsecutiveHits = 0;
            _obscuredHoverLeaveSinceUtc = null;
            return;
        }

        if (!TryGetCursorWindowPoint(out Point winPt)) return;
        EvaluateWebcamHoverPoint(winPt);
    }

    private void EvaluateWebcamHoverPoint(Point winPt)
    {
        if (!IsWindowMaximizedOrFullScreen) return;

        bool inWebcamZone = IsInWebcamHoverZone(winPt);
        bool overDock = IsCursorOverVisibleDock(winPt);

        if (!_isHoverRevealed)
        {
            if (inWebcamZone)
            {
                _webcamHoverConsecutiveHits = 0;
                _isHoverRevealed = true;
                _obscuredHoverLeaveSinceUtc = null;
                ShowDockCore();
            }
            else
            {
                _webcamHoverConsecutiveHits = 0;
            }
            return;
        }

        if (inWebcamZone || overDock || IsHoverRevealLocked())
        {
            _obscuredHoverLeaveSinceUtc = null;
            if (_isDockHiding || IslandContainer.Visibility != Visibility.Visible)
            {
                ShowDockCore();
            }
        }
        else
        {
            _webcamHoverConsecutiveHits = 0;
            if (_obscuredHoverLeaveSinceUtc == null)
            {
                _obscuredHoverLeaveSinceUtc = DateTime.UtcNow;
            }
            else if ((DateTime.UtcNow - _obscuredHoverLeaveSinceUtc.Value) >= HoverExitGracePeriod)
            {
                _isHoverRevealed = false;
                _obscuredHoverLeaveSinceUtc = null;
                HideDockSmooth();
            }
        }
    }

    private void HideDockImmediate()
    {
        _isDockHiding = false;
        _isHoverRevealed = false;
        _webcamHoverConsecutiveHits = 0;
        _obscuredHoverLeaveSinceUtc = null;

        if (_isExpanded)
        {
            CollapseDock();
        }

        TopEdgeHotspot.Visibility = Visibility.Collapsed;

        IslandContainer.BeginAnimation(OpacityProperty, null);
        IslandContainer.Opacity = 0.0;
        IslandContainer.Visibility = Visibility.Collapsed;

        DetachedBubbleContainer.BeginAnimation(OpacityProperty, null);
        DetachedBubbleContainer.Opacity = 0.0;
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;

        DetachedLeftContainer.BeginAnimation(OpacityProperty, null);
        DetachedLeftContainer.Opacity = 0.0;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;
    }

    private void HideDockSmooth()
    {
        if (!IsWindowMaximizedOrFullScreen) return;

        if (_isExpanded)
        {
            CollapseDock();
        }

        TopEdgeHotspot.Visibility = Visibility.Collapsed;

        if (IslandContainer.Visibility != Visibility.Visible)
        {
            _isDockHiding = false;
            return;
        }

        if (_isDockHiding) return;
        _isDockHiding = true;

        DetachedBubbleContainer.BeginAnimation(OpacityProperty, null);
        DetachedBubbleContainer.Opacity = 0.0;
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;

        DetachedLeftContainer.BeginAnimation(OpacityProperty, null);
        DetachedLeftContainer.Opacity = 0.0;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;

        double startOpacity = IslandContainer.Opacity;
        var fadeOut = new DoubleAnimation(startOpacity, 0.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fadeOut.Completed += (s, e) =>
        {
            if (!_isDockHiding) return;
            _isDockHiding = false;
            IslandContainer.BeginAnimation(OpacityProperty, null);
            IslandContainer.Opacity = 0.0;
            IslandContainer.Visibility = Visibility.Collapsed;
        };
        IslandContainer.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void ShowDockSmooth()
    {
        if (!CanAutoShowDock) return;
        ShowDockCore();
    }

    private void ShowDockCore()
    {
        bool alreadyFullyVisible = !_isDockHiding &&
                                   IslandContainer.Visibility == Visibility.Visible &&
                                   IslandContainer.Opacity >= 0.99;
        if (alreadyFullyVisible) return;

        _isDockHiding = false;
        TopEdgeHotspot.Visibility = Visibility.Collapsed;

        double startOpacity = IslandContainer.Visibility == Visibility.Visible ? IslandContainer.Opacity : 0.0;
        IslandContainer.BeginAnimation(OpacityProperty, null);
        IslandContainer.Opacity = startOpacity;
        IslandContainer.Visibility = Visibility.Visible;
        WindowHelper.EnsureTopMost(this);

        var anim = new DoubleAnimation(startOpacity, 1.0, DockContentFadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        IslandContainer.BeginAnimation(OpacityProperty, anim);
    }

    private void OnSettingsChanged(IslandSettings settings)
    {
        ApplyUserSettings(settings, syncWeather: true);
    }

    private bool? _lastAppliedStartup;
    private bool? _lastAppliedUseSystemAccent;
    private string? _lastAppliedAccentHex;
    private IslandSettings? _lastAppliedSettings;

    private void ApplyUserSettings(IslandSettings settings, bool syncWeather)
    {
        var previousSettings = _lastAppliedSettings;
        _lastAppliedSettings = settings;
        if (!settings.RevealOnWebcamHover)
        {
            _isHoverRevealed = false;
            _webcamHoverConsecutiveHits = 0;
        }
        if (!settings.AutoExpandOnHover)
        {
            _isTimerHovered = _isVoiceRecHovered = _isAlarmHovered = false;
            CompactScreenRecordingView_MouseLeave(this, null!);
            UpdateTimerHoverPresentation();
            UpdateVoiceRecordingHoverPresentation();
            UpdateAlarmHoverPresentation();
            if (_expandedByHover) CollapseDock();
        }
        _isNotchMode = settings.IsNotchAttachedMode;
        IslandNotch.IsNotchMode = _isNotchMode;
        IslandShadow.IsNotchMode = _isNotchMode;
        Top = _isNotchMode ? 0 : 8;

        double cornerRadius = Math.Clamp(settings.CornerRadius, 8.0, 24.0);
        IslandNotch.CornerRadius = cornerRadius;
        IslandShadow.CornerRadius = cornerRadius;
        IslandShadow.Visibility = settings.ShowShadow ? Visibility.Visible : Visibility.Collapsed;
        IslandContainer.AllowDrop = settings.EnableDragDropClipboard;
        foreach (WifiNetworkGlyph glyph in new[]
                 { MediaWifiStatusGlyph, TimerWifiStatusGlyph, VoiceWifiStatusGlyph, ScreenRecordingWifiStatusGlyph, ClockWifiStatusGlyph })
            glyph.Visibility = IsWifiActivityActive ? Visibility.Visible : Visibility.Collapsed;

        if (_lastAppliedStartup != settings.LaunchOnStartup)
        {
            bool applied = settings.LaunchOnStartup
                ? AutoStartService.EnsureAutoStartRegistered()
                : AutoStartService.DisableAutoStart();
            if (applied) _lastAppliedStartup = settings.LaunchOnStartup;
        }

        if (_lastAppliedUseSystemAccent != settings.UseSystemAccent ||
            !string.Equals(_lastAppliedAccentHex, settings.CustomAccentHex, StringComparison.OrdinalIgnoreCase))
        {
            _lastAppliedUseSystemAccent = settings.UseSystemAccent;
            _lastAppliedAccentHex = settings.CustomAccentHex;

            if (!settings.UseSystemAccent)
            {
                try
                {
                    var customColor = (Color)ColorConverter.ConvertFromString(settings.CustomAccentHex);
                    var customBrush = new SolidColorBrush(customColor);
                    customBrush.Freeze();
                    Application.Current.Resources["AccentColorBrush"] = customBrush;
                    Application.Current.Resources["AccentLimeBrush"] = customBrush;
                    CompactEqualizer.AccentBrush = customBrush;
                    ExpandedDefaultOrb.Fill = customBrush;
                }
                catch { }
            }
            else
            {
                ApplyThemeResources();
            }
        }

        UpdatePrivacyIndicatorsUI(settings.EnablePrivacyDots && _privacyService.IsCameraInUse,
            settings.EnablePrivacyDots && _privacyService.IsMicrophoneInUse);

        // Turning off a module also clears any transient UI it already owns.
        if (!settings.EnableBatteryAndPower)
        {
            _isChargingAlertActive = _isPowerModeAlertActive = false;
            _chargingAlertTimer.Stop();
            _powerModeAlertTimer.Stop();
        }
        if (!settings.EnableSystemStatus && previousSettings?.EnableSystemStatus != false)
        {
            _isUnlockAlertActive = _isSilentRingAlertActive = _isDndAlertActive = _isNightModeAlertActive = false;
            _unlockAlertTimer.Stop();
            _silentRingAlertTimer.Stop();
            _dndAlertTimer.Stop();
            _nightModeAlertTimer.Stop();
            foreach (var view in new[] { CompactUnlockView, CompactSilentRingView, CompactDndView, CompactNightModeView })
            {
                view.BeginAnimation(OpacityProperty, null);
                view.Opacity = 1;
            }
        }
        if (!settings.EnableBluetooth)
        {
            _isBluetoothAlertActive = false;
            _activeBluetoothDevice = null;
            _bluetoothAlertTimer.Stop();
        }
        if (!settings.EnableNotifications)
        {
            _isNotificationAlertActive = false;
            _currentNotification = null;
            _notificationAlertTimer.Stop();
            if (_isIncomingCallActive) DismissIncomingCall(userAction: false);
        }
        if (!settings.EnableTimersAndAlarms)
        {
            _isAlarmActive = false;
            StopAlarmWiggleAnimation();
        }
        if (!settings.EnableMediaAndLyrics)
        {
            CompactEqualizer.IsPlaying = SplitEqualizer.IsPlaying = false;
            _lyricsService.LoadTrack(string.Empty, string.Empty, TimeSpan.Zero, false, false);
            ExpandedLyricsButton.Visibility = Visibility.Collapsed;
        }
        if (!settings.EnableRecordingIndicators)
        {
            StopRecordingWaveformAnimation();
            StopScreenRecPulseDot();
        }
        if (!settings.EnableWifi)
        {
            _isWifiAlertActive = false;
            _wifiAlertTimer.Stop();
        }
        if (!settings.EnableDragDropClipboard)
        {
            _clipboardFeedbackTimer.Stop();
            if (IsFeedbackSurfaceActive) ResetDragDropState();
        }

        if (_isExpanded && (!IsCategoryEnabled(_activeCategory, settings) ||
            (_activeCategory == IslandCategory.MultiOperations &&
             !IsMusicActive && !IsAnyTimerActive && !IsVoiceRecordingActive && !IsScreenRecordingActive)))
        {
            CollapseDock();
        }

        OnPowerStatusChanged();
        if (syncWeather && _weatherService != null &&
            (previousSettings == null || previousSettings.EnableWeatherAndClock != settings.EnableWeatherAndClock ||
             previousSettings.WeatherCity != settings.WeatherCity ||
             previousSettings.WeatherUseCelsius != settings.WeatherUseCelsius ||
             previousSettings.WeatherRefreshRequest != settings.WeatherRefreshRequest))
        {
            if (settings.EnableWeatherAndClock) _weatherService.Start(refreshImmediately: false);
            else _weatherService.Stop();
            _ = SyncWeatherSettingsAsync();
        }

        if (previousSettings == null || previousSettings.HideInMaximizedOrFullScreen != settings.HideInMaximizedOrFullScreen ||
            previousSettings.RevealOnWebcamHover != settings.RevealOnWebcamHover ||
            previousSettings.WebcamHoverHeight != settings.WebcamHoverHeight)
            OnForegroundAppStateChanged(_appStateTracker.CurrentState);
        if (previousSettings?.EnableMediaAndLyrics == false && settings.EnableMediaAndLyrics)
            OnTrackChanged(_mediaManager.CurrentTrack);
        if (previousSettings?.EnableTimersAndAlarms == false && settings.EnableTimersAndAlarms)
        {
            OnWindowsClockTimerChanged(_windowsClockService.ActiveTimer);
            OnFocusTimerTick();
            SyncClockAlarm();
            if (_alarmService.IsRinging && !_isAlarmActive) OnAlarmStateChanged(true, _alarmService.CurrentTitle);
        }
        if (previousSettings?.EnableRecordingIndicators == false && settings.EnableRecordingIndicators)
        {
            OnVoiceRecordingStateChanged(new VoiceRecordingInfo
            {
                IsRecording = _voiceRecordingService.IsRecording, IsPaused = _voiceRecordingService.IsPaused,
                IsCall = _voiceRecordingService.IsCallActive, Duration = _voiceRecordingService.CurrentDuration,
                AppName = _voiceRecordingService.ActiveAppName
            });
            OnScreenRecordingStateChanged(new ScreenRecordingInfo
            {
                IsRecording = _screenRecordingService.IsRecording, IsPaused = _screenRecordingService.IsPaused,
                Duration = _screenRecordingService.CurrentDuration, AppName = _screenRecordingService.ActiveAppName
            });
        }
        UpdateCompactViewVisibility();
        if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
        {
            UpdateMultiOperationsUI();
            AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
        }
        if (!_isExpanded)
        {
            AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
        }
    }

    private static bool IsCategoryEnabled(IslandCategory category, IslandSettings settings) => category switch
    {
        IslandCategory.MediaPlayback or IslandCategory.LiveLyrics => settings.EnableMediaAndLyrics,
        IslandCategory.AppNotification or IslandCategory.IncomingCall => settings.EnableNotifications,
        IslandCategory.MultiOperations => settings.EnableMediaAndLyrics || settings.EnableTimersAndAlarms || settings.EnableRecordingIndicators,
        IslandCategory.FocusTimer or IslandCategory.TimerQuickSet => settings.EnableTimersAndAlarms,
        IslandCategory.VoiceRecording or IslandCategory.ScreenRecording => settings.EnableRecordingIndicators,
        IslandCategory.DeviceBattery or IslandCategory.ChargingAnimation => settings.EnableBatteryAndPower,
        IslandCategory.BluetoothDevice => settings.EnableBluetooth,
        IslandCategory.LiveClipboard => settings.EnableDragDropClipboard,
        IslandCategory.IdleClockWeather => settings.EnableWeatherAndClock,
        _ => true
    };

    private readonly System.Threading.SemaphoreSlim _weatherSettingsGate = new(1, 1);

    private async Task SyncWeatherSettingsAsync()
    {
        await _weatherSettingsGate.WaitAsync();
        try
        {
            var settings = _settingsService.Current;
            if (!settings.EnableWeatherAndClock) return;
            bool unitChanged = _weatherService.Settings.UseCelsius != settings.WeatherUseCelsius;
            // A cached/fallback city can also be marked auto-detected. Explicit
            // Auto syncs must ask for the current location again.
            bool locationChanged = string.IsNullOrWhiteSpace(settings.WeatherCity) ||
                !string.Equals(_weatherService.Settings.City, settings.WeatherCity, StringComparison.OrdinalIgnoreCase);
            if (unitChanged) _weatherService.SetUnit(settings.WeatherUseCelsius);
            if (locationChanged)
            {
                if (string.IsNullOrWhiteSpace(settings.WeatherCity)) await _weatherService.AutoDetectLocationAsync();
                else await _weatherService.SetLocationAsync(settings.WeatherCity);
            }
            else await _weatherService.RefreshWeatherAsync();
        }
        catch (Exception ex) { App.Log($"Weather settings sync failed: {ex.Message}"); }
        finally { _weatherSettingsGate.Release(); }
    }

    private void OnThemeChanged()
    {
        Dispatcher.Invoke(() =>
        {
            ApplyThemeResources();
            UpdateControlThemeColors();
        });
    }

    private void ApplyThemeResources()
    {
        Application.Current.Resources["AccentColorBrush"] = _themeService.AccentBrush;
        Application.Current.Resources["AccentLimeBrush"] = _themeService.AccentBrush;
        Application.Current.Resources["SurfaceDarkBrush"] = _themeService.SurfaceDarkBrush;
        Application.Current.Resources["SurfaceBorderBrush"] = _themeService.SurfaceBorderBrush;
        Application.Current.Resources["SubtleHoverBrush"] = _themeService.SubtleHoverBrush;
        Application.Current.Resources["TextPrimaryBrush"] = _themeService.TextPrimaryBrush;
        Application.Current.Resources["TextSecondaryBrush"] = _themeService.TextSecondaryBrush;
        Application.Current.Resources["CardBackgroundBrush"] = _themeService.CardBackgroundBrush;
        Application.Current.Resources["PlayButtonBackgroundBrush"] = _themeService.PlayButtonBackgroundBrush;
        Application.Current.Resources["PlayButtonForegroundBrush"] = _themeService.PlayButtonForegroundBrush;
        Application.Current.Resources["CircleButtonBackgroundBrush"] = _themeService.CircleButtonBackgroundBrush;

        if (!_themeService.IsDarkTheme)
        {
            IslandShadowEffect.Color = Color.FromArgb(255, 60, 60, 70);
            IslandShadowEffect.Opacity = 0.25;
            IslandShadowEffect.BlurRadius = 18;
            IslandShadow.Fill = new SolidColorBrush(Color.FromRgb(220, 220, 225));
        }
        else
        {
            IslandShadowEffect.Color = Colors.Black;
            IslandShadowEffect.Opacity = 0.55;
            IslandShadowEffect.BlurRadius = 22;
            IslandShadow.Fill = new SolidColorBrush(Colors.Black);
        }

        UpdateControlThemeColors();
    }

    private void UpdateControlThemeColors()
    {
        var accent = _themeService.AccentBrush;
        if (_settingsService?.Current is { UseSystemAccent: false } settings)
        {
            try { accent = new SolidColorBrush((Color)ColorConverter.ConvertFromString(settings.CustomAccentHex)); }
            catch { }
        }
        Application.Current.Resources["AccentColorBrush"] = accent;
        Application.Current.Resources["AccentLimeBrush"] = accent;
        CompactEqualizer.AccentBrush = accent;

        if (_themeService.IsDarkTheme)
        {
            PlayPauseButton.Background = new SolidColorBrush(Colors.White);
            PlayPauseIcon.Foreground = new SolidColorBrush(Colors.Black);
        }
        else
        {
            PlayPauseButton.Background = accent;
            PlayPauseIcon.Foreground = _themeService.PlayButtonForegroundBrush;
        }

        PreviousButton.Foreground = _themeService.TextSecondaryBrush;
        NextButton.Foreground = _themeService.TextSecondaryBrush;
        ExpandedOrbSymbol.Foreground = _themeService.PlayButtonForegroundBrush;
        ExpandedDefaultOrb.Fill = accent;
    }

    private void PositionWindow()
    {
        double screenWidth = SystemParameters.PrimaryScreenWidth;
        Left = (screenWidth - Width) / 2.0;
        Top = _isNotchMode ? 0 : 8;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.Log("MainWindow OnLoaded started");
        WindowHelper.MakeToolWindow(this);
        WindowHelper.EnsureTopMost(this);

        var helper = new WindowInteropHelper(this);
        _appStateTracker.SetDockHwnd(helper.Handle);
        _appStateTracker.CheckNow();

        var source = HwndSource.FromHwnd(helper.Handle);
        source?.AddHook(WndProc);

        ApplyThemeResources();
        UpdateClock();
        OnPowerStatusChanged();
        UpdateNightModePillVisibility();
        UpdateCompactViewVisibility();
        _wifiService.Start();
        IslandContainer.Width = CurrentCompactWidth;
        IslandContainer.Height = CurrentCompactHeight;
        ApplyUserSettings(_settingsService.Current, syncWeather: true);
        _volumeManager.PollVolumeState(forceNotify: true);

        // Simple recording indicator: blink once per second without scaling or glow.
        var pulse = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(500))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        ScreenRecPulseDot.BeginAnimation(OpacityProperty, pulse);
        OnTrackChanged(_mediaManager.CurrentTrack);
        _ = _notificationService.StartAsync();

        // Initialize Brightness level
        try
        {
            int b = BrightnessManager.GetBrightness();
            HardwareBrightnessSlider.Value = b;
            HardwareBrightnessText.Text = $"{b}%";
        }
        catch { }

        // Trigger unlock animation on initial launch (if not obscured by maximized/fullscreen window)
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (CanAutoShowDock)
            {
                TriggerUnlockAnimation();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);

        if (IsWindowMaximizedOrFullScreen)
        {
            _webcamHoverTimer.Start();
            if (IsCursorCurrentlyInWebcamHoverRegion())
            {
                _isHoverRevealed = true;
                ShowDockCore();
            }
            else
            {
                HideDockImmediate();
            }
        }

        App.Log("MainWindow OnLoaded finished");
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_msgTaskbarCreated != 0 && (uint)msg == _msgTaskbarCreated)
        {
            App.Log("TaskbarCreated received: Explorer restarted, re-aligning dock");
            PositionWindow();
            WindowHelper.EnsureTopMost(this);
        }

        if (msg == 0x0218) // WM_POWERBROADCAST: instant notification of AC line, battery, or power mode change
        {
            _powerService?.PollNow();
            _powerModeService?.CheckSystemPowerMode();
        }

        if (msg == 0x0046) // WM_WINDOWPOSCHANGING: keep topmost unconditionally
        {
            try
            {
                var wp = System.Runtime.InteropServices.Marshal.PtrToStructure<WindowHelper.WINDOWPOS>(lParam);
                wp.hwndInsertAfter = (IntPtr)(-1); // HWND_TOPMOST
                System.Runtime.InteropServices.Marshal.StructureToPtr(wp, lParam, false);
            }
            catch { }
        }

        if (msg == WindowHelper.WM_NCHITTEST)
        {
            int x = (short)(lParam.ToInt64() & 0xFFFF);
            int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

            Point windowPoint = PointFromScreen(new Point(x, y));

            if (IslandContainer.Visibility == Visibility.Visible && !_isDockHiding)
            {
                Point islandPoint = IslandContainer.TranslatePoint(new Point(0, 0), this);
                double hitWidth = IslandContainer.ActualWidth;
                double hitHeight = IslandContainer.ActualHeight;
                if (_isDragActive)
                {
                    hitWidth = Math.Max(hitWidth, DragHoverWidth);
                    hitHeight = Math.Max(hitHeight, DragHoverHeight);
                }
                Rect islandRect = new Rect(islandPoint.X - (hitWidth - IslandContainer.ActualWidth) / 2.0, islandPoint.Y, hitWidth, hitHeight);

                if (islandRect.Contains(windowPoint))
                {
                    handled = true;
                    return (IntPtr)WindowHelper.HTCLIENT;
                }
            }

            if (DetachedBubbleContainer.Visibility == Visibility.Visible && DetachedBubbleContainer.Opacity > 0.1)
            {
                Point bubblePoint = DetachedBubbleContainer.TranslatePoint(new Point(0, 0), this);
                Rect bubbleRect = new Rect(bubblePoint.X, bubblePoint.Y, DetachedBubbleContainer.ActualWidth, DetachedBubbleContainer.ActualHeight);

                if (bubbleRect.Contains(windowPoint))
                {
                    handled = true;
                    return (IntPtr)WindowHelper.HTCLIENT;
                }
            }

            if (DetachedLeftContainer.Visibility == Visibility.Visible && DetachedLeftContainer.Opacity > 0.1)
            {
                Point leftBubblePoint = DetachedLeftContainer.TranslatePoint(new Point(0, 0), this);
                Rect leftBubbleRect = new Rect(leftBubblePoint.X, leftBubblePoint.Y, DetachedLeftContainer.ActualWidth, DetachedLeftContainer.ActualHeight);

                if (leftBubbleRect.Contains(windowPoint))
                {
                    handled = true;
                    return (IntPtr)WindowHelper.HTCLIENT;
                }
            }

            if (TopEdgeHotspot.Visibility == Visibility.Visible)
            {
                Point hotspotPoint = TopEdgeHotspot.TranslatePoint(new Point(0, 0), this);
                Rect hotspotRect = new Rect(hotspotPoint.X, hotspotPoint.Y, TopEdgeHotspot.ActualWidth, TopEdgeHotspot.ActualHeight);

                if (hotspotRect.Contains(windowPoint))
                {
                    handled = true;
                    return (IntPtr)WindowHelper.HTCLIENT;
                }
            }

            handled = true;
            return (IntPtr)WindowHelper.HTTRANSPARENT;
        }

        return IntPtr.Zero;
    }

    private void OnIslandMouseEnter(object sender, MouseEventArgs e)
    {
        _autoCollapseTimer.Stop();
        _bluetoothHoverCollapseTimer.Stop();

        if (_activeCategory == IslandCategory.LiveLyrics || IsFeedbackSurfaceActive)
        {
            return;
        }

        if (CompactAlarmView.Visibility == Visibility.Visible)
        {
            IslandContainer.Cursor = Cursors.Hand;
            return;
        }

        int activeOps = 0;
        if (IsMusicActive) activeOps++;
        if (IsAnyTimerActive) activeOps++;
        if (IsVoiceRecordingActive || IsScreenRecordingActive) activeOps++;

        IslandContainer.Cursor = (activeOps > 0 || _isBluetoothAlertActive || HasActiveAlert) ? Cursors.Hand : Cursors.Arrow;

        if (!_settingsService.Current.AutoExpandOnHover)
        {
            return;
        }

        if (!_isExpanded)
        {
            if (_isBluetoothAlertActive)
            {
                _bluetoothAlertTimer.Stop();
                ExpandDock(IslandCategory.BluetoothDevice, fromHover: true);
                return;
            }

            if (activeOps > 1)
            {
                ExpandDock(IslandCategory.MultiOperations, fromHover: true);
                return;
            }

            if ((activeOps == 1 && !IsAnyTimerActive && !IsVoiceRecordingActive) || _isIncomingCallActive || _isNotificationAlertActive || _isChargingAlertActive ||
                (_shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard))
            {
                ExpandDock(fromHover: true);
            }
        }
    }

    private bool IsPointerOverDock => IslandContainer.IsMouseOver ||
        DetachedLeftContainer.IsMouseOver || DetachedBubbleContainer.IsMouseOver;

    private bool CanAutoCollapse => _isExpanded && !_isPinned && !_isDraggingSlider &&
        !IsFeedbackSurfaceActive && _activeCategory != IslandCategory.LiveLyrics &&
        !(_activeCategory == IslandCategory.AppNotification && _isNotificationAlertActive) &&
        !(_activeCategory == IslandCategory.IncomingCall && _isIncomingCallActive) &&
        (_activeCategory != IslandCategory.IdleClockWeather || IdleWeatherSettingsPanel.Visibility != Visibility.Visible);

    private void OnIslandMouseLeave(object sender, MouseEventArgs e)
    {
        ScheduleTimerHoverExit();
        ScheduleHoverCollapse();
    }

    private void ScheduleHoverCollapse()
    {
        if (!CanAutoCollapse) return;

        var timer = _activeCategory == IslandCategory.BluetoothDevice
            ? _bluetoothHoverCollapseTimer
            : _autoCollapseTimer;
        timer.Stop();
        timer.Start();
    }

    private void OnIslandMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            _simBtToggle = !_simBtToggle;
            if (_simBtToggle)
            {
                _bluetoothService.SimulateConnection("Buds T110");
            }
            else
            {
                _bluetoothService.SimulateConnection("Aryan's iPhone", 60);
            }
            return;
        }

        if (e.ChangedButton == MouseButton.Right && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _privacyService.CycleSimulation();
            return;
        }

        if (e.ChangedButton == MouseButton.Right && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            _simBtToggle = !_simBtToggle;
            if (_simBtToggle)
            {
                _bluetoothService.SimulateConnection("Buds T110");
            }
            else
            {
                _bluetoothService.SimulateConnection("Aryan's iPhone", 60);
            }
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            if (!_isExpanded)
            {
                if (CompactAlarmView.Visibility == Visibility.Visible)
                {
                    _isAlarmHovered = !_isAlarmHovered;
                    UpdateAlarmHoverPresentation();
                    return;
                }

                if (CompactLiveTimerView.Visibility == Visibility.Visible)
                {
                    SetTimerHover(!_isTimerHovered);
                    return;
                }

                if (CompactVoiceRecordingView.Visibility == Visibility.Visible && !_voiceRecordingService.IsCallActive)
                {
                    _isVoiceRecHovered = !_isVoiceRecHovered;
                    UpdateVoiceRecordingHoverPresentation();
                    return;
                }
                ExpandDock();
            }
            else if (_activeCategory == IslandCategory.IdleClockWeather && IdleWeatherSettingsPanel.Visibility != Visibility.Visible)
            {
                if (e.OriginalSource is not System.Windows.Controls.TextBox && e.OriginalSource is not Wpf.Ui.Controls.TextBox)
                {
                    CollapseDock();
                }
            }
        }
    }

    private void ExpandDock(IslandCategory? preferredCategory = null, bool fromHover = false)
    {
        if (IsFeedbackSurfaceActive) return;
        if (!CanAutoShowDock) return;
        if (_isExpanded) return;

        int activeOps = 0;
        if (IsMusicActive) activeOps++;
        if (IsAnyTimerActive) activeOps++;
        if (IsVoiceRecordingActive || IsScreenRecordingActive) activeOps++;

        if (preferredCategory.HasValue)
        {
            if (!IsCategoryEnabled(preferredCategory.Value, _settingsService.Current)) return;
            _activeCategory = preferredCategory.Value;
        }
        else if (_isIncomingCallActive)
        {
            _activeCategory = IslandCategory.IncomingCall;
        }
        else if (_isBluetoothAlertActive)
        {
            _activeCategory = IslandCategory.BluetoothDevice;
        }
        else if (_isNotificationAlertActive && _currentNotification != null)
        {
            _activeCategory = IslandCategory.AppNotification;
        }
        else if (_isChargingAlertActive)
        {
            _activeCategory = IslandCategory.DeviceBattery;
        }
        else if (activeOps > 1)
        {
            _activeCategory = IslandCategory.MultiOperations;
        }
        else if (IsVoiceRecordingActive)
        {
            _activeCategory = IslandCategory.VoiceRecording;
        }
        else if (IsScreenRecordingActive)
        {
            _activeCategory = IslandCategory.VoiceRecording;
        }
        else if (IsAnyTimerActive)
        {
            _activeCategory = IslandCategory.FocusTimer;
        }
        else if (IsMusicActive)
        {
            _activeCategory = IslandCategory.MediaPlayback;
        }
        else if (_shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard)
        {
            _activeCategory = IslandCategory.LiveClipboard;
        }
        else
        {
            if (!_settingsService.Current.EnableWeatherAndClock)
            {
                return;
            }
            _activeCategory = IslandCategory.IdleClockWeather;
        }

        _isExpanded = true;
        _expandedByHover = fromHover;
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;

        CompactView.BeginAnimation(OpacityProperty, null);
        CompactView.Opacity = 0.0;
        CompactView.Visibility = Visibility.Collapsed;

        ExpandedContainer.Visibility = Visibility.Visible;
        ShowActiveCategoryView();
        var fadeIn = new DoubleAnimation(0.0, 1.0, DockContentFadeDuration);
        ExpandedContainer.BeginAnimation(OpacityProperty, fadeIn);
    }

    private void CollapseDock()
    {
        _expandedByHover = false;
        if (IsFeedbackSurfaceActive) return;
        if (!_isExpanded) return;
        _isExpanded = false;

        if (_activeCategory == IslandCategory.BluetoothDevice)
        {
            _isBluetoothAlertActive = false;
            _activeBluetoothDevice = null;
        }
        else if (_activeCategory == IslandCategory.LiveLyrics)
        {
            _activeCategory = IslandCategory.MediaPlayback;
            UpdateLyricsIconState();
        }
        else if (_activeCategory == IslandCategory.IdleClockWeather)
        {
            IdleWeatherSettingsPanel.Visibility = Visibility.Collapsed;
            IdleWeatherMainPanel.Visibility = Visibility.Visible;
        }

        // Restore non-activating window mode when collapsing
        WindowHelper.SetActivationEnabled(this, false);

        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);

        // Restore shadow effect in case charging green pulse was active
        IslandShadowEffect.Color = _themeService.IsDarkTheme ? Colors.Black : Color.FromArgb(255, 60, 60, 70);
        IslandShadowEffect.Opacity = _themeService.IsDarkTheme ? 0.55 : 0.25;
        IslandShadowEffect.BlurRadius = _themeService.IsDarkTheme ? 22 : 18;

        ExpandedContainer.BeginAnimation(OpacityProperty, null);
        ExpandedContainer.Opacity = 0.0;
        ExpandedContainer.Visibility = Visibility.Collapsed;

        CompactView.Visibility = Visibility.Visible;
        UpdateCompactViewVisibility();
        var fadeIn = new DoubleAnimation(0.0, 1.0, DockContentFadeDuration);
        CompactView.BeginAnimation(OpacityProperty, fadeIn);
    }

    private void AnimateIsland(double targetWidth, double targetHeight)
    {
        // Copy/share feedback owns both the dock surface and its geometry. Background
        // services can keep reporting state, but cannot resize or morph the dock until
        // the feedback timeout restores the normal presentation.
        if (IsFeedbackSurfaceActive)
        {
            return;
        }

        if (_isExpanded && GetActiveExpandedView() is { Visibility: Visibility.Visible } expandedView)
        {
            var size = MeasureExpandedContent(expandedView, new Size(targetWidth, targetHeight));
            targetWidth = size.Width;
            targetHeight = size.Height;
        }
        else if (!_isExpanded)
        {
            if (CompactView.Children.OfType<FrameworkElement>().FirstOrDefault(view => view.Visibility == Visibility.Visible) is { } content)
            {
                // Settings size the empty notch. Active cards grow to fit their content and padding.
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                targetWidth = Math.Max(targetWidth, Math.Min(MaximumPopupWidth,
                    Math.Ceiling(content.DesiredSize.Width) + CompactView.Margin.Left + CompactView.Margin.Right + 8));
                targetHeight = Math.Max(targetHeight, Math.Ceiling(content.DesiredSize.Height) + 10);
                if (content == CompactLiveTimerView) targetHeight = Math.Max(targetHeight, 38);
            }
            CompactView.Height = targetHeight;
        }

        // The transparent host used to stop at 260px even if a card needed more.
        if (Height < targetHeight + 28) Height = targetHeight + 28;
        if (Width < targetWidth + 40)
        {
            Width = targetWidth + 40;
            PositionWindow();
        }

        if (_isExpanded && _activeCategory is IslandCategory.AppNotification or IslandCategory.IncomingCall &&
            ((double)IslandContainer.GetAnimationBaseValue(WidthProperty) != targetWidth ||
             (double)IslandContainer.GetAnimationBaseValue(HeightProperty) != targetHeight))
            App.Log($"Popup sizing: {_activeCategory} {targetWidth:0}x{targetHeight:0}");

        bool compactTimer = !_isExpanded && CompactLiveTimerView.Visibility == Visibility.Visible;
        AnimateIslandDimension(WidthProperty, targetWidth, compactTimer);
        AnimateIslandDimension(HeightProperty, targetHeight, compactTimer);

        UpdateSplitBubbleAnimation(targetWidth);
    }

    private void AnimateIslandDimension(DependencyProperty property, double target, bool compactTimer = false)
    {
        // Activity updates can send the same target while the resize is running.
        if ((double)IslandContainer.GetAnimationBaseValue(property) == target) return;

        double current = (double)IslandContainer.GetValue(property);
        IEasingFunction ease = compactTimer ? new CubicEase { EasingMode = EasingMode.EaseOut } : target > current
            ? new BackEase { Amplitude = 0.12, EasingMode = EasingMode.EaseOut }
            : new QuarticEase { EasingMode = EasingMode.EaseOut };
        var animation = new DoubleAnimation(current, target, compactTimer ? TimeSpan.FromMilliseconds(180) : DockResizeDuration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, 120);
        // These dimensions are local XAML values, not bindings. SetCurrentValue
        // only coerces an animated value and can fall back to the original 160x36
        // when the animation advances. Commit the real base value first.
        IslandContainer.SetValue(property, target);
        IslandContainer.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateSplitBubbleAnimation(double mainIslandTargetWidth)
    {
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;
    }

    private void UpdateDetachedLeftContent()
    {
        if (IsVoiceRecordingActive)
        {
            bool isCall = _voiceRecordingService?.IsCallActive ?? false;
            DetachedLeftMicIcon.Visibility = isCall ? Visibility.Collapsed : Visibility.Visible;
            DetachedLeftCallIcon.Visibility = isCall ? Visibility.Visible : Visibility.Collapsed;
            DetachedLeftTimerIcon.Visibility = Visibility.Collapsed;

            DetachedLeftTimerText.Foreground = isCall ? CallGreenBrush : RecRedBrush;
            DetachedLeftTimerText.Text = isCall ? "call" : "rec";
        }
        else if (IsAnyTimerActive)
        {
            DetachedLeftMicIcon.Visibility = Visibility.Collapsed;
            DetachedLeftCallIcon.Visibility = Visibility.Collapsed;
            DetachedLeftTimerIcon.Visibility = Visibility.Visible;

            DetachedLeftTimerText.Foreground = Brushes.White;
            DetachedLeftTimerText.Text = DetachedTimerCountdownText.Text;
        }
    }

    public void SwitchCategory(IslandCategory cat)
    {
        if (!IsCategoryEnabled(cat, _settingsService.Current)) return;
        _activeCategory = cat;
        ShowActiveCategoryView();
    }

    private void ShowActiveCategoryView()
    {
        if (IsFeedbackSurfaceActive) return;
        ViewMediaPlayback.Visibility = _activeCategory == IslandCategory.MediaPlayback ? Visibility.Visible : Visibility.Collapsed;
        ViewDeviceBattery.Visibility = _activeCategory == IslandCategory.DeviceBattery ? Visibility.Visible : Visibility.Collapsed;
        ViewAppNotification.Visibility = _activeCategory == IslandCategory.AppNotification ? Visibility.Visible : Visibility.Collapsed;
        ViewFocusTimer.Visibility = _activeCategory == IslandCategory.FocusTimer ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveActivities.Visibility = _activeCategory == IslandCategory.LiveActivities ? Visibility.Visible : Visibility.Collapsed;
        ViewHardwareLevels.Visibility = _activeCategory == IslandCategory.HardwareVolumeBrightness ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveClipboard.Visibility = _activeCategory == IslandCategory.LiveClipboard ? Visibility.Visible : Visibility.Collapsed;
        ViewWindowSnapping.Visibility = _activeCategory == IslandCategory.WindowSnapping ? Visibility.Visible : Visibility.Collapsed;
        ViewTimerQuickSet.Visibility = _activeCategory == IslandCategory.TimerQuickSet ? Visibility.Visible : Visibility.Collapsed;
        ViewVoiceRecording.Visibility = _activeCategory == IslandCategory.VoiceRecording ? Visibility.Visible : Visibility.Collapsed;
        ViewBluetoothDevice.Visibility = _activeCategory == IslandCategory.BluetoothDevice ? Visibility.Visible : Visibility.Collapsed;
        ViewIncomingCall.Visibility = _activeCategory == IslandCategory.IncomingCall ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveLyrics.Visibility = _activeCategory == IslandCategory.LiveLyrics ? Visibility.Visible : Visibility.Collapsed;
        ViewIdleClockWeather.Visibility = _activeCategory == IslandCategory.IdleClockWeather ? Visibility.Visible : Visibility.Collapsed;
        ViewMultiOperations.Visibility = _activeCategory == IslandCategory.MultiOperations ? Visibility.Visible : Visibility.Collapsed;
        if (_activeCategory == IslandCategory.IdleClockWeather)
        {
            UpdateIdleClockAndWeatherUI();
        }
        else if (_activeCategory == IslandCategory.MultiOperations)
        {
            UpdateMultiOperationsUI();
        }

        if (_isExpanded)
        {
            DetachedBubbleContainer.Visibility = Visibility.Collapsed;
            DetachedLeftContainer.Visibility = Visibility.Collapsed;
            ResizeExpandedDock();
        }
        else
        {
            ExpandedContainer.Visibility = Visibility.Collapsed;
            ExpandedContainer.Opacity = 0.0;
        }
    }

    private double MaximumPopupWidth => Math.Min(620.0, Math.Max(120.0, SystemParameters.WorkArea.Width - 40));
    private double MaximumPopupHeight => Math.Min(440.0, Math.Max(120.0, SystemParameters.WorkArea.Height * 0.55));

    private FrameworkElement? GetActiveExpandedView() => _activeCategory switch
    {
        IslandCategory.AppNotification => ViewAppNotification,
        IslandCategory.IncomingCall => ViewIncomingCall,
        IslandCategory.MediaPlayback => ViewMediaPlayback,
        IslandCategory.DeviceBattery or IslandCategory.ChargingAnimation => ViewDeviceBattery,
        IslandCategory.FocusTimer => ViewFocusTimer,
        IslandCategory.LiveActivities => ViewLiveActivities,
        IslandCategory.HardwareVolumeBrightness => ViewHardwareLevels,
        IslandCategory.LiveClipboard => ViewLiveClipboard,
        IslandCategory.WindowSnapping => ViewWindowSnapping,
        IslandCategory.TimerQuickSet => ViewTimerQuickSet,
        IslandCategory.VoiceRecording or IslandCategory.ScreenRecording => ViewVoiceRecording,
        IslandCategory.BluetoothDevice => ViewBluetoothDevice,
        IslandCategory.LiveLyrics => ViewLiveLyrics,
        IslandCategory.IdleClockWeather => ViewIdleClockWeather,
        IslandCategory.MultiOperations => ViewMultiOperations,
        _ => null
    };

    private void ResizeExpandedDock()
    {
        if (!_isExpanded) return;
        var preferred = _activeCategory switch
        {
            IslandCategory.AppNotification => new Size(320, 76),
            IslandCategory.IncomingCall => new Size(440, 82),
            IslandCategory.BluetoothDevice => new Size(ExpandedBluetoothWidth, ExpandedBluetoothHeight),
            IslandCategory.LiveLyrics => new Size(ExpandedLyricsWidth, ExpandedLyricsHeight),
            IslandCategory.IdleClockWeather => new Size(380, 86),
            IslandCategory.MultiOperations => new Size(ExpandedWidth, GetMultiOperationsHeight()),
            _ => new Size(ExpandedWidth, ExpandedHeight)
        };
        AnimateIsland(preferred.Width, preferred.Height);
    }

    private Size MeasureExpandedContent(FrameworkElement view, Size preferred)
    {
        double horizontalInset = ExpandedContainer.Margin.Left + ExpandedContainer.Margin.Right;
        double verticalInset = ExpandedContainer.Margin.Top + ExpandedContainer.Margin.Bottom;
        if (view == ViewAppNotification)
            NotificationContentScroller.MaxHeight = MaximumPopupHeight - verticalInset;

        // Measure without the old island bounds, then remeasure at the chosen
        // width so line wrapping contributes its real height before animation.
        view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = Math.Clamp(Math.Ceiling(view.DesiredSize.Width + horizontalInset),
            Math.Min(preferred.Width, MaximumPopupWidth), MaximumPopupWidth);
        view.Measure(new Size(Math.Max(1, width - horizontalInset), double.PositiveInfinity));
        double height = Math.Clamp(Math.Ceiling(view.DesiredSize.Height + verticalInset),
            Math.Min(preferred.Height, MaximumPopupHeight), MaximumPopupHeight);
        return new Size(width, height);
    }

    private double GetMultiOperationsHeight()
    {
        int count = 0;
        if (IsMusicActive) count++;
        if (IsAnyTimerActive) count++;
        if (IsVoiceRecordingActive || IsScreenRecordingActive) count++;
        if (count >= 3) return 192.0;
        if (count == 2) return 140.0;
        return ExpandedHeight;
    }

    private void UpdateMultiOperationsUI()
    {
        if (ViewMultiOperations == null) return;

        // 1. Media Row
        if (IsMusicActive && _mediaManager?.CurrentTrack != null)
        {
            MultiOpMediaRow.Visibility = Visibility.Visible;
            MultiOpMediaTitle.Text = string.IsNullOrWhiteSpace(_mediaManager.CurrentTrack.Title) ? "Music" : _mediaManager.CurrentTrack.Title;
            MultiOpMediaArtist.Text = string.IsNullOrWhiteSpace(_mediaManager.CurrentTrack.Artist) ? "Media Player" : _mediaManager.CurrentTrack.Artist;
            MultiOpPlayGlyph.Visibility = IsMusicPlaying ? Visibility.Collapsed : Visibility.Visible;
            MultiOpPauseGlyph.Visibility = IsMusicPlaying ? Visibility.Visible : Visibility.Collapsed;
            if (_mediaManager.CurrentTrack.Thumbnail != null)
            {
                MultiOpAlbumImage.Source = _mediaManager.CurrentTrack.Thumbnail;
                MultiOpAlbumImage.Visibility = Visibility.Visible;
                MultiOpAlbumSymbol.Visibility = Visibility.Collapsed;
            }
            else
            {
                MultiOpAlbumImage.Source = null;
                MultiOpAlbumImage.Visibility = Visibility.Collapsed;
                MultiOpAlbumSymbol.Visibility = Visibility.Visible;
            }
        }
        else
        {
            MultiOpMediaRow.Visibility = Visibility.Collapsed;
        }

        // 2. Timer Row
        if (IsAnyTimerActive)
        {
            MultiOpTimerRow.Visibility = Visibility.Visible;
            var clockTimer = _windowsClockService.ActiveTimer;
            if (_windowsClockService.HasActiveTimer && clockTimer != null)
            {
                MultiOpTimerTitle.Text = string.IsNullOrWhiteSpace(clockTimer.Name) ? "Timer" : clockTimer.Name;
                MultiOpTimerCountdown.Text = $"{FormatRemainingTime(clockTimer.RemainingTime)} remaining";
                MultiOpTimerToggleBtn.Content = clockTimer.IsRunning ? "Pause" : "Resume";
            }
            else if (_focusService.IsRunning || _focusService.Remaining > TimeSpan.Zero)
            {
                MultiOpTimerTitle.Text = "Focus Timer";
                MultiOpTimerCountdown.Text = $"{FormatRemainingTime(_focusService.Remaining, roundUp: true)} remaining";
                MultiOpTimerToggleBtn.Content = _focusService.IsRunning ? "Pause" : "Resume";
            }
        }
        else
        {
            MultiOpTimerRow.Visibility = Visibility.Collapsed;
        }

        // 3. Recording Row (Voice or Screen)
        if (IsVoiceRecordingActive || IsScreenRecordingActive)
        {
            MultiOpRecordingRow.Visibility = Visibility.Visible;
            if (IsVoiceRecordingActive)
            {
                MultiOpRecordingTitle.Text = "Voice Recording";
                MultiOpRecordingDuration.Text = $"{FormatRecordingDuration(_voiceRecordingService.CurrentDuration)} recorded";
                MultiOpRecordingToggleBtn.Content = _voiceRecordingService.IsPaused ? "Resume" : "Pause";
            }
            else
            {
                MultiOpRecordingTitle.Text = "Screen Recording";
                MultiOpRecordingDuration.Text = $"{FormatRecordingDuration(_screenRecordingService.CurrentDuration)} recorded";
                MultiOpRecordingToggleBtn.Content = _screenRecordingService.IsPaused ? "Resume" : "Pause";
            }
        }
        else
        {
            MultiOpRecordingRow.Visibility = Visibility.Collapsed;
        }

        // Dividers
        MultiOpDivider1.Visibility = (MultiOpMediaRow.Visibility == Visibility.Visible &&
            (MultiOpTimerRow.Visibility == Visibility.Visible || MultiOpRecordingRow.Visibility == Visibility.Visible))
            ? Visibility.Visible : Visibility.Collapsed;

        MultiOpDivider2.Visibility = (MultiOpTimerRow.Visibility == Visibility.Visible &&
            MultiOpRecordingRow.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string FormatRecordingDuration(TimeSpan duration)
    {
        int totalMins = (int)duration.TotalMinutes;
        int secs = duration.Seconds;
        return duration.Hours > 0
            ? $"{duration.Hours}:{duration.Minutes:D2}:{secs:D2}"
            : $"{totalMins:D2}:{secs:D2}";
    }

    private void ExpandedVoiceRecToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsVoiceRecordingActive)
        {
            _voiceRecordingService.TogglePauseResume();
            bool isPaused = _voiceRecordingService.IsPaused;
            ExpandedVoiceRecToggleBtn.Content = isPaused ? "Resume" : "Pause";
            if (MultiOpRecordingToggleBtn != null) MultiOpRecordingToggleBtn.Content = isPaused ? "Resume" : "Pause";
        }
        else if (IsScreenRecordingActive)
        {
            _screenRecordingService.TogglePauseResume();
            bool isPaused = _screenRecordingService.IsPaused;
            ExpandedVoiceRecToggleBtn.Content = isPaused ? "Resume" : "Pause";
            if (MultiOpRecordingToggleBtn != null) MultiOpRecordingToggleBtn.Content = isPaused ? "Resume" : "Pause";
        }
    }

    private void ExpandedVoiceRecStopBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsVoiceRecordingActive)
        {
            _voiceRecordingService.StopActiveRecording();
        }
        else if (IsScreenRecordingActive)
        {
            _screenRecordingService.StopActiveRecording();
        }
        if (_isExpanded && (_activeCategory == IslandCategory.VoiceRecording || _activeCategory == IslandCategory.ScreenRecording))
        {
            CollapseDock();
        }
        UpdateCompactViewVisibility();
    }

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableMediaAndLyrics) return;
            if (track.HasMedia)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);

                if (!_isNotificationAlertActive && _activeCategory != IslandCategory.AppNotification && _activeCategory != IslandCategory.LiveLyrics && _activeCategory != IslandCategory.MultiOperations)
                {
                    _activeCategory = IslandCategory.MediaPlayback;
                }

                if (track.IsDetectedBrowser)
                {
                    ExpandedLyricsButton.Visibility = Visibility.Collapsed;
                    if (_activeCategory == IslandCategory.LiveLyrics)
                    {
                        _activeCategory = IslandCategory.MediaPlayback;
                        ShowActiveCategoryView();
                        AnimateIsland(ExpandedWidth, ExpandedHeight);
                        UpdateLyricsIconState();
                    }
                }

                _lyricsService.LoadTrack(track.Artist, track.Title, track.Duration, track.IsPlaying, track.IsDetectedBrowser);

                CompactEqualizer.IsPlaying = track.IsPlaying;

                ExpandedTitleText.Text = string.IsNullOrWhiteSpace(track.Title) ? "Now Playing" : track.Title;
                ExpandedArtistText.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Audio" : track.Artist;

                if (track.Thumbnail != null)
                {
                    ExpandedAlbumImage.Source = track.Thumbnail;
                    ExpandedAlbumImage.Visibility = Visibility.Visible;
                    ExpandedDefaultOrb.Visibility = Visibility.Collapsed;
                    ExpandedOrbSymbol.Visibility = Visibility.Collapsed;

                    CompactAlbumImage.Source = track.Thumbnail;
                    CompactAlbumImage.Visibility = Visibility.Visible;
                    CompactDefaultOrb.Visibility = Visibility.Collapsed;
                    CompactOrbSymbol.Visibility = Visibility.Collapsed;

                    SplitAlbumImage.Source = track.Thumbnail;
                    SplitAlbumImage.Visibility = Visibility.Visible;
                    SplitDefaultOrb.Visibility = Visibility.Collapsed;
                    SplitOrbSymbol.Visibility = Visibility.Collapsed;
                }
                else
                {
                    ExpandedAlbumImage.Source = null;
                    ExpandedAlbumImage.Visibility = Visibility.Collapsed;
                    ExpandedDefaultOrb.Visibility = Visibility.Visible;
                    ExpandedOrbSymbol.Visibility = Visibility.Visible;

                    CompactAlbumImage.Source = null;
                    CompactAlbumImage.Visibility = Visibility.Collapsed;
                    CompactDefaultOrb.Visibility = Visibility.Visible;
                    CompactOrbSymbol.Visibility = Visibility.Visible;

                    SplitAlbumImage.Source = null;
                    SplitAlbumImage.Visibility = Visibility.Collapsed;
                    SplitDefaultOrb.Visibility = Visibility.Visible;
                    SplitOrbSymbol.Visibility = Visibility.Visible;
                }

                SplitEqualizer.IsPlaying = track.IsPlaying;
                PlayPauseIcon.Symbol = track.IsPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24;
                if (MultiOpPlayGlyph != null && MultiOpPauseGlyph != null)
                {
                    MultiOpPlayGlyph.Visibility = track.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
                    MultiOpPauseGlyph.Visibility = track.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
                }

                UpdateCompactViewVisibility();
                if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
                {
                    UpdateMultiOperationsUI();
                }
            }
            else
            {
                if (_isExpanded && (_activeCategory == IslandCategory.MediaPlayback || _activeCategory == IslandCategory.LiveLyrics))
                {
                    CollapseDock();
                }

                _lyricsService.LoadTrack(string.Empty, string.Empty, TimeSpan.Zero, false, false);
                ExpandedLyricsButton.Visibility = Visibility.Collapsed;

                ExpandedTitleText.Text = "No Media Playing";
                ExpandedArtistText.Text = "Play music or video on your system";
                ExpandedAlbumImage.Source = null;
                ExpandedAlbumImage.Visibility = Visibility.Collapsed;
                ExpandedDefaultOrb.Visibility = Visibility.Visible;
                ExpandedOrbSymbol.Visibility = Visibility.Visible;

                SplitAlbumImage.Source = null;
                SplitAlbumImage.Visibility = Visibility.Collapsed;
                SplitDefaultOrb.Visibility = Visibility.Visible;
                SplitOrbSymbol.Visibility = Visibility.Visible;
                SplitEqualizer.IsPlaying = false;

                PlayPauseIcon.Symbol = SymbolRegular.Play24;
                CompactEqualizer.IsPlaying = false;

                UpdateCompactViewVisibility();
            }

            UpdateControlThemeColors();
        });
    }

    private void OnVolumeChanged(float vol, bool isMuted)
    {
        Dispatcher.Invoke(() =>
        {
            int volPct = (int)Math.Round(vol * 100.0);
            HardwareVolumeBar.Value = volPct;
            HardwareVolumeText.Text = $"{volPct}%";

            bool isSilent = isMuted || volPct == 0;

            if (!_muteStateInitialized)
            {
                _muteStateInitialized = true;
                _lastMuteState = isSilent;
                return;
            }

            if (isSilent != _lastMuteState)
            {
                _lastMuteState = isSilent;
                ShowSilentRingAnimation(isSilent);
            }
        });
    }

    private void OnFocusAssistChanged(FocusAssistState state)
    {
        Dispatcher.Invoke(() =>
        {
            ShowDndAnimation(state);
        });
    }

    public void ShowSilentRingAnimation(bool isSilent)
    {
        if (!_settingsService.Current.EnableSystemStatus) return;
        _silentRingAlertTimer.Stop();

        ClearTemporaryAlerts(keepSilentRing: true);
        _isSilentRingAlertActive = true;

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        if (isSilent)
        {
            CompactSilentBadge.Visibility = Visibility.Visible;
            CompactRingBadge.Visibility = Visibility.Collapsed;
            CompactSilentRingText.Text = "Silent";
            CompactSilentRingText.Foreground = new SolidColorBrush(Color.FromRgb(255, 69, 58)); // #FF453A iOS Coral Red
        }
        else
        {
            CompactSilentBadge.Visibility = Visibility.Collapsed;
            CompactRingBadge.Visibility = Visibility.Visible;
            CompactSilentRingText.Text = "Ring";
            CompactSilentRingText.Foreground = Brushes.White;
        }

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        UpdateCompactViewVisibility();

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactSilentRingView.BeginAnimation(OpacityProperty, fadeIn);

        _silentRingAlertTimer.Interval = TimeSpan.FromSeconds(3.5);
        _silentRingAlertTimer.Start();
    }

    public void ShowDndAnimation(FocusAssistState state)
    {
        if (!_settingsService.Current.EnableSystemStatus) return;
        _dndAlertTimer.Stop();

        ClearTemporaryAlerts(keepDnd: true);
        _isDndAlertActive = true;

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        if (state == FocusAssistState.Off)
        {
            CompactDndText.Text = "Focus Off";
            CompactDndText.Foreground = Brushes.White;
            CompactDndBadge.Background = new SolidColorBrush(Color.FromArgb(120, 175, 82, 222));
        }
        else
        {
            CompactDndText.Text = "Do Not Disturb";
            CompactDndText.Foreground = new SolidColorBrush(Color.FromRgb(175, 82, 222)); // #AF52DE iOS Purple
            CompactDndBadge.Background = new SolidColorBrush(Color.FromRgb(175, 82, 222));
        }

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        UpdateCompactViewVisibility();

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactDndView.BeginAnimation(OpacityProperty, fadeIn);

        _dndAlertTimer.Interval = TimeSpan.FromSeconds(3.5);
        _dndAlertTimer.Start();
    }

    private void OnNightModeChanged(bool isNightModeOn)
    {
        Dispatcher.Invoke(() =>
        {
            ShowNightModeAnimation(isNightModeOn);
            UpdateNightModePillVisibility();
        });
    }

    public void ShowNightModeAnimation(bool isNightModeOn)
    {
        if (!_settingsService.Current.EnableSystemStatus) return;
        _nightModeAlertTimer.Stop();

        ClearTemporaryAlerts(keepNightMode: true);
        _isNightModeAlertActive = true;

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        if (isNightModeOn)
        {
            CompactNightModeText.Text = "Night Mode On";
            CompactNightModeText.Foreground = new SolidColorBrush(Color.FromRgb(255, 159, 10)); // #FF9F0A Apple vibrant orange
            CompactNightModeBadge.Background = new SolidColorBrush(Color.FromRgb(255, 149, 0)); // #FF9500
            CompactNightModeMoonIcon.Fill = Brushes.White;
        }
        else
        {
            CompactNightModeText.Text = "Night Mode Off";
            CompactNightModeText.Foreground = Brushes.White;
            CompactNightModeBadge.Background = new SolidColorBrush(Color.FromArgb(120, 255, 149, 0));
            CompactNightModeMoonIcon.Fill = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
        }

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        UpdateCompactViewVisibility();

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactNightModeView.BeginAnimation(OpacityProperty, fadeIn);

        _nightModeAlertTimer.Interval = TimeSpan.FromSeconds(3.5);
        _nightModeAlertTimer.Start();
    }

    private void UpdateNightModePillVisibility()
    {
        bool isNight = _settingsService.Current.EnableSystemStatus && (_nightLightService?.IsNightModeActive ?? false);
        CompactNightModePill.Visibility = isNight ? Visibility.Visible : Visibility.Collapsed;
        CompactMediaNightMoon.Visibility = isNight ? Visibility.Visible : Visibility.Collapsed;
        CompactTimerNightMoon.Visibility = isNight ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CompactClockView_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            _simBtToggle = !_simBtToggle;
            if (_simBtToggle)
            {
                _bluetoothService.SimulateConnection("Buds T110");
            }
            else
            {
                _bluetoothService.SimulateConnection("Aryan's iPhone", 60);
            }
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                _privacyService.CycleSimulation();
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                _simBtToggle = !_simBtToggle;
                if (_simBtToggle)
                {
                    _bluetoothService.SimulateConnection("Buds T110");
                }
                else
                {
                    _bluetoothService.SimulateConnection("Aryan's iPhone", 60);
                }
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                _voiceRecordingService.SimulateToggle();
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                CycleTestPowerMode();
            }
            else if (_isAlarmActive)
            {
                _alarmService.Dismiss();
            }
            else
            {
                _alarmService.TriggerAlarm("Alarm");
            }
        }
    }

    private void CompactNightModePill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ChangedButton == MouseButton.Right)
        {
            _nightLightService.SimulateToggle();
        }
        else
        {
            _nightLightService.OpenNightLightSettings();
        }
    }

    private void OnAlarmStateChanged(bool isRinging, string alarmTitle)
    {
        if (isRinging && !_settingsService.Current.EnableTimersAndAlarms)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            _isAlarmActive = isRinging;
            if (!isRinging) _isAlarmHovered = false;
            string cleanTitle = UwpResourceResolver.Clean(alarmTitle, "Alarm");
            CompactAlarmTitleText.Text = string.IsNullOrWhiteSpace(cleanTitle) ? "Alarm" : cleanTitle;

            if (isRinging)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);

                // Clear any temporary compact alerts
                if (_isUnlockAlertActive)
                {
                    _isUnlockAlertActive = false;
                    _unlockAlertTimer.Stop();
                    CompactUnlockView.Visibility = Visibility.Collapsed;
                }
                if (_isSilentRingAlertActive)
                {
                    _isSilentRingAlertActive = false;
                    _silentRingAlertTimer.Stop();
                    CompactSilentRingView.Visibility = Visibility.Collapsed;
                }
                if (_isDndAlertActive)
                {
                    _isDndAlertActive = false;
                    _dndAlertTimer.Stop();
                    CompactDndView.Visibility = Visibility.Collapsed;
                }
                if (_isNightModeAlertActive)
                {
                    _isNightModeAlertActive = false;
                    _nightModeAlertTimer.Stop();
                    CompactNightModeView.Visibility = Visibility.Collapsed;
                }
                if (_isChargingAlertActive)
                {
                    _isChargingAlertActive = false;
                    _chargingAlertTimer.Stop();
                    CompactChargingView.Visibility = Visibility.Collapsed;
                }

                if (_isExpanded)
                {
                    _isExpanded = false;
                    ExpandedContainer.Visibility = Visibility.Collapsed;
                    CompactView.Visibility = Visibility.Visible;
                    CompactView.Opacity = 1.0;
                }

                StartAlarmWiggleAnimation();
            }
            else
            {
                StopAlarmWiggleAnimation();
            }

            UpdateAlarmHoverPresentation();
            UpdateCompactViewVisibility();
            if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
        });
    }

    private void CompactAlarmView_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!IsAlarmActive) return;
        _isAlarmHovered = _settingsService.Current.AutoExpandOnHover;
        UpdateAlarmHoverPresentation();
    }

    private void CompactAlarmView_MouseLeave(object sender, MouseEventArgs e)
    {
        _isAlarmHovered = false;
        UpdateAlarmHoverPresentation();
    }

    private bool _alarmCommandPending;

    private async void AlarmSnoozeButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await HandleAlarmCommandAsync((FrameworkElement)sender, snooze: true);
    }

    private async void AlarmDismissButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await HandleAlarmCommandAsync((FrameworkElement)sender, snooze: false);
    }

    private async Task HandleAlarmCommandAsync(FrameworkElement source, bool snooze)
    {
        if (_alarmCommandPending || !IsAlarmActive) return;

        if (_alarmService.ActiveNotificationId is not uint id)
        {
            if (snooze) _alarmService.Snooze();
            else _alarmService.Dismiss();
            return;
        }

        var alarm = _notificationService.ActiveNotifications.FirstOrDefault(n => n.Id == id);
        if (alarm?.ClockAlarmTitle == null) return;

        _alarmCommandPending = true;
        try
        {
            bool changed = await _notificationService.ControlClockAlarmAsync(alarm, snooze);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_alarmService.ActiveNotificationId != id) return;
                if (changed) _alarmService.Dismiss();
                else if (source.IsVisible) ShowControlFeedback(source, "Open the Clock alarm in Notification Center and try again.");
            });
        }
        finally
        {
            await Dispatcher.InvokeAsync(() => _alarmCommandPending = false);
        }
    }

    private void UpdateAlarmHoverPresentation()
    {
        bool expanded = IsAlarmActive && _isAlarmHovered;
        bool snoozed = _alarmService.IsSnoozed;
        CompactAlarmTitleText.Visibility = expanded || snoozed ? Visibility.Visible : Visibility.Collapsed;
        AlarmSnoozeButton.Visibility = expanded && !snoozed ? Visibility.Visible : Visibility.Collapsed;
        CompactAlarmIconViewbox.Width = CompactAlarmIconViewbox.Height = expanded ? 28 : 22;
        AlarmDismissButton.Width = AlarmDismissButton.Height = expanded ? 32 : 28;

        AnimateCompactActivityState();
    }

    private void OnAlarmSnoozeStarted(TimeSpan duration)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableTimersAndAlarms) return;
            int mins = (int)duration.TotalMinutes;
            CompactAlarmTitleText.Text = $"Snooze {mins}:00";
            CompactAlarmView.Visibility = Visibility.Visible;
            AlarmSnoozeButton.Visibility = Visibility.Collapsed;
            AlarmDismissButton.Visibility = Visibility.Visible;
            if (_isExpanded)
            {
                CollapseDock();
            }
            AnimateCompactActivityState();
            UpdateCompactViewVisibility();
        });
    }

    private void OnAlarmSnoozeTick(TimeSpan remaining)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableTimersAndAlarms) return;
            if (!_alarmService.IsSnoozed) return;
            int mins = (int)remaining.TotalMinutes;
            int secs = remaining.Seconds;
            CompactAlarmTitleText.Text = $"Snooze {mins}:{secs:D2}";
            CompactAlarmView.Visibility = Visibility.Visible;
            AlarmSnoozeButton.Visibility = Visibility.Collapsed;
            AlarmDismissButton.Visibility = Visibility.Visible;
            UpdateCompactViewVisibility();
        });
    }

    private void StartAlarmWiggleAnimation()
    {
        var anim = new DoubleAnimation(-8.0, 8.0, TimeSpan.FromMilliseconds(75))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        AlarmIconRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private void StopAlarmWiggleAnimation()
    {
        AlarmIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        AlarmIconRotate.Angle = 0;
    }

    private void ClearTemporaryAlerts(
        bool keepPowerMode = false,
        bool keepWifi = false,
        bool keepCharging = false,
        bool keepSilentRing = false,
        bool keepDnd = false,
        bool keepNightMode = false,
        bool keepBluetooth = false,
        bool keepNotification = false,
        bool keepUnlock = false)
    {
        if (!keepUnlock && _isUnlockAlertActive)
        {
            _isUnlockAlertActive = false;
            _unlockAlertTimer.Stop();
            CompactUnlockView.BeginAnimation(OpacityProperty, null);
            CompactUnlockView.Opacity = 1.0;
            CompactUnlockView.Visibility = Visibility.Collapsed;
        }
        if (!keepSilentRing && _isSilentRingAlertActive)
        {
            _isSilentRingAlertActive = false;
            _silentRingAlertTimer.Stop();
            CompactSilentRingView.BeginAnimation(OpacityProperty, null);
            CompactSilentRingView.Opacity = 1.0;
            CompactSilentRingView.Visibility = Visibility.Collapsed;
        }
        if (!keepDnd && _isDndAlertActive)
        {
            _isDndAlertActive = false;
            _dndAlertTimer.Stop();
            CompactDndView.BeginAnimation(OpacityProperty, null);
            CompactDndView.Opacity = 1.0;
            CompactDndView.Visibility = Visibility.Collapsed;
        }
        if (!keepNightMode && _isNightModeAlertActive)
        {
            _isNightModeAlertActive = false;
            _nightModeAlertTimer.Stop();
            CompactNightModeView.BeginAnimation(OpacityProperty, null);
            CompactNightModeView.Opacity = 1.0;
            CompactNightModeView.Visibility = Visibility.Collapsed;
        }
        if (!keepCharging && _isChargingAlertActive)
        {
            _isChargingAlertActive = false;
            _chargingAlertTimer.Stop();
            CompactChargingView.BeginAnimation(OpacityProperty, null);
            CompactChargingView.Opacity = 1.0;
            CompactChargingView.Visibility = Visibility.Collapsed;
        }
        if (!keepBluetooth && _isBluetoothAlertActive)
        {
            _isBluetoothAlertActive = false;
            _bluetoothAlertTimer.Stop();
            _activeBluetoothDevice = null;
            CompactBluetoothView.BeginAnimation(OpacityProperty, null);
            CompactBluetoothView.Opacity = 1.0;
            CompactBluetoothView.Visibility = Visibility.Collapsed;
        }
        if (!keepNotification && _isNotificationAlertActive)
        {
            _isNotificationAlertActive = false;
            _notificationAlertTimer.Stop();
            CompactNotificationView.BeginAnimation(OpacityProperty, null);
            CompactNotificationView.Opacity = 1.0;
            CompactNotificationView.Visibility = Visibility.Collapsed;
        }
        if (!keepPowerMode && _isPowerModeAlertActive)
        {
            _isPowerModeAlertActive = false;
            _powerModeAlertTimer.Stop();
            CompactPowerModeView.BeginAnimation(OpacityProperty, null);
            CompactPowerModeView.Opacity = 1.0;
            CompactPowerModeView.Visibility = Visibility.Collapsed;
        }
        if (!keepWifi && _isWifiAlertActive)
        {
            _isWifiAlertActive = false;
            _wifiAlertTimer.Stop();
            CompactWifiView.BeginAnimation(OpacityProperty, null);
            CompactWifiView.Opacity = 1.0;
            CompactWifiView.Visibility = Visibility.Collapsed;
        }
    }

    public void TriggerWifiConnectedAlert(string networkName, bool isHotspot)
    {
        App.Log($"TriggerWifiConnectedAlert: Network='{networkName}', Hotspot={isHotspot}");

        // Test/manual triggers also represent a live connection. Real watcher
        // events set these before calling this method, so this is idempotent.
        if (isHotspot) _isHotspotActive = true;
        else _isWifiConnected = true;
        if (!_settingsService.Current.EnableWifi) return;

        // Clear other alerts but keep this Wi-Fi alert active
        ClearTemporaryAlerts(keepWifi: true);
        _isWifiAlertActive = true;

        CompactWifiStatusText.Text = networkName;
        CompactWifiLayout.Visibility = isHotspot ? Visibility.Collapsed : Visibility.Visible;
        CompactHotspotLayout.Visibility = isHotspot ? Visibility.Visible : Visibility.Collapsed;
        CompactWifiIcon.Visibility = isHotspot ? Visibility.Collapsed : Visibility.Visible;
        CompactHotspotIcon.Visibility = isHotspot ? Visibility.Visible : Visibility.Collapsed;
        if (isHotspot)
        {
            CompactHotspotCountText.Text = _lastHotspotClientCount.ToString();
        }

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        UpdateCompactViewVisibility();

        CompactWifiView.BeginAnimation(OpacityProperty, null);
        CompactWifiView.Opacity = 0.0;
        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactWifiView.BeginAnimation(OpacityProperty, fadeIn);

        // Strict 5-second auto-dismiss timer
        _wifiAlertTimer.Stop();
        _wifiAlertTimer.Interval = TimeSpan.FromSeconds(5.0);
        _wifiAlertTimer.Start();

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);
    }

    public void DismissWifiAlert()
    {
        _wifiAlertTimer.Stop();
        if (!_isWifiAlertActive && CompactWifiView.Visibility == Visibility.Collapsed) return;

        App.Log("DismissWifiAlert: 5s alert elapsed; fading out Wi-Fi notch view.");
        _isWifiAlertActive = false;

        var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
        fadeOut.Completed += (s, e) =>
        {
            CompactWifiView.BeginAnimation(OpacityProperty, null);
            CompactWifiView.Opacity = 1.0;
            CompactWifiView.Visibility = Visibility.Collapsed;
            UpdateCompactViewVisibility();
        };
        CompactWifiView.BeginAnimation(OpacityProperty, fadeOut);
    }

    private bool _simBtToggle = false;
    private int _testPowerModeIndex = 0;
    private void CycleTestPowerMode()
    {
        var modes = new[] { WindowsPowerMode.BestPowerEfficiency, WindowsPowerMode.Balanced, WindowsPowerMode.BestPerformance };
        _testPowerModeIndex = (_testPowerModeIndex + 1) % modes.Length;
        _powerModeService.SimulateMode(modes[_testPowerModeIndex]);
    }

    private void OnPowerModeChanged(WindowsPowerMode mode)
    {
        Dispatcher.Invoke(() =>
        {
            ShowPowerModeAlert(mode);
        });
    }

    public void ShowPowerModeAlert(WindowsPowerMode mode)
    {
        if (!_settingsService.Current.EnableBatteryAndPower) return;
        ClearTemporaryAlerts(keepPowerMode: true);
        _activePowerMode = mode;
        _isPowerModeAlertActive = true;
        _powerModeAlertTimer.Stop();
        _powerModeAlertTimer.Interval = TimeSpan.FromSeconds(3.0);

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        Color accentColor;
        SolidColorBrush badgeBrush;
        string title;

        switch (mode)
        {
            case WindowsPowerMode.BestPowerEfficiency:
                title = "Best Power Efficiency";
                accentColor = Color.FromRgb(48, 209, 88); // #30D158 Apple Green
                badgeBrush = new SolidColorBrush(Color.FromRgb(48, 209, 88));
                break;

            case WindowsPowerMode.BestPerformance:
                title = "Best Performance";
                accentColor = Color.FromRgb(255, 59, 48); // #FF3B30 Apple Red
                badgeBrush = new SolidColorBrush(Color.FromRgb(255, 59, 48));
                break;

            case WindowsPowerMode.Balanced:
            default:
                title = "Balanced";
                accentColor = Color.FromRgb(0, 122, 255); // #007AFF Apple Blue
                badgeBrush = new SolidColorBrush(Color.FromRgb(0, 122, 255));
                break;
        }

        CompactPowerModeBadge.Background = badgeBrush;
        PowerModeBadgeGlow.Color = accentColor;
        CompactPowerModeLeafIcon.Visibility = (mode == WindowsPowerMode.BestPowerEfficiency) ? Visibility.Visible : Visibility.Collapsed;
        CompactPowerModeText.Text = title;
        CompactPowerModeText.Foreground = new SolidColorBrush(accentColor);

        // Hide other compact views & show Power Mode view
        UpdateCompactViewVisibility();

        CompactPowerModeView.Opacity = 0.0;
        CompactPowerModeView.Visibility = Visibility.Visible;

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        // Animate island container width dynamically based on mode and active indicators
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);

        // Ambient edge glow matching mode color
        IslandShadowEffect.Color = accentColor;
        IslandShadowEffect.Opacity = 0.40;
        IslandShadowEffect.BlurRadius = 24;

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactPowerModeView.BeginAnimation(OpacityProperty, fadeIn);

        _powerModeAlertTimer.Start();
    }

    private void CompactPowerModeView_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:powersleep") { UseShellExecute = true });
        }
        catch { }
    }

    private FileSystemWatcher? _btTriggerWatcher;
    private FileSystemWatcher? _testTriggerWatcher;
    private void SetupBluetoothTestTriggerWatcher()
    {
        try
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            _btTriggerWatcher = new FileSystemWatcher(dir, "bt_trigger.txt")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _btTriggerWatcher.Changed += (s, e) => HandleTriggerFile(e.FullPath);
            _btTriggerWatcher.Created += (s, e) => HandleTriggerFile(e.FullPath);

            _testTriggerWatcher = new FileSystemWatcher(dir, "test_trigger.txt")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _testTriggerWatcher.Changed += (s, e) => HandleTriggerFile(e.FullPath);
            _testTriggerWatcher.Created += (s, e) => HandleTriggerFile(e.FullPath);
        }
        catch { }
    }

    private void HandleTriggerFile(string path)
    {
        try
        {
            System.Threading.Thread.Sleep(60);
            if (!File.Exists(path)) return;
            string text = File.ReadAllText(path).Trim();
            App.Log($"HandleTriggerFile: received '{text}'");
            if (string.IsNullOrWhiteSpace(text)) return;
            try { File.Delete(path); } catch { }

            string[] parts = text.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries);
            string name = parts[0].Trim();

            if (name.Equals("silent", StringComparison.OrdinalIgnoreCase) || name.Equals("mute", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowSilentRingAnimation(true));
                return;
            }
            if (name.Equals("ring", StringComparison.OrdinalIgnoreCase) || name.Equals("unmute", StringComparison.OrdinalIgnoreCase) || name.Equals("sound", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowSilentRingAnimation(false));
                return;
            }
            if (name.Equals("night_on", StringComparison.OrdinalIgnoreCase) || name.Equals("night_mode", StringComparison.OrdinalIgnoreCase) || name.Equals("night", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowNightModeAnimation(true));
                return;
            }
            if (name.Equals("night_off", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowNightModeAnimation(false));
                return;
            }
            if (name.Equals("power", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(CycleTestPowerMode);
                return;
            }
            if (name.Equals("call", StringComparison.OrdinalIgnoreCase) || name.Equals("incoming_call", StringComparison.OrdinalIgnoreCase))
            {
                string caller = parts.Length > 1 ? parts[1].Trim() : "Aryan";
                string app = parts.Length > 2 ? parts[2].Trim() : "WhatsApp";
                Dispatcher.Invoke(() =>
                {
                    var callNotif = new IslandNotification
                    {
                        AppName = app,
                        Title = caller,
                        Message = "Incoming voice call",
                        ReceivedTime = DateTime.Now
                    };
                    ShowIncomingCall(callNotif);
                });
                return;
            }
            if (name.Equals("timer", StringComparison.OrdinalIgnoreCase))
            {
                int mins = parts.Length > 1 && int.TryParse(parts[1].Trim(), out int m) ? m : 5;
                Dispatcher.Invoke(() =>
                {
                    _focusService.Start(mins);
                    ShowDockSmooth();
                    WindowHelper.EnsureTopMost(this);
                });
                return;
            }
            if (name.Equals("timer_stop", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => _focusService.Stop());
                return;
            }
            if (name.Equals("alarm", StringComparison.OrdinalIgnoreCase))
            {
                string alarmTitle = parts.Length > 1 ? parts[1].Trim() : "Morning Alarm";
                Dispatcher.Invoke(() => _alarmService.TriggerAlarm(alarmTitle));
                return;
            }
            if (name.Equals("battery", StringComparison.OrdinalIgnoreCase) || name.Equals("charging", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowBatteryAlert(BatteryAlertType.Charging));
                return;
            }
            if (name.Equals("low_battery", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowBatteryAlert(BatteryAlertType.LowBattery));
                return;
            }
            if (name.Equals("unplugged", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowBatteryAlert(BatteryAlertType.Unplugged));
                return;
            }
            if (name.Equals("privacy_cam", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => _privacyService.ToggleCameraSimulation());
                return;
            }
            if (name.Equals("privacy_mic", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => _privacyService.ToggleMicrophoneSimulation());
                return;
            }
            if (name.Equals("dnd", StringComparison.OrdinalIgnoreCase) || name.Equals("dnd_on", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowDndAnimation(FocusAssistState.PriorityOnly));
                return;
            }
            if (name.Equals("dnd_off", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowDndAnimation(FocusAssistState.Off));
                return;
            }
            if (name.Equals("wifi", StringComparison.OrdinalIgnoreCase))
            {
                string net = parts.Length > 1 ? parts[1].Trim() : "Jio_5";
                Dispatcher.Invoke(() => TriggerWifiConnectedAlert(net, false));
                return;
            }
            if (name.Equals("hotspot", StringComparison.OrdinalIgnoreCase))
            {
                string net = parts.Length > 1 ? parts[1].Trim() : "iPhone Hotspot";
                Dispatcher.Invoke(() => TriggerWifiConnectedAlert(net, true));
                return;
            }
            if (name.Equals("power_save", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("low_power", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("power_efficiency", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowPowerModeAlert(WindowsPowerMode.BestPowerEfficiency));
                return;
            }
            if (name.Equals("power_balanced", StringComparison.OrdinalIgnoreCase) || name.Equals("balanced", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowPowerModeAlert(WindowsPowerMode.Balanced));
                return;
            }
            if (name.Equals("power_perf", StringComparison.OrdinalIgnoreCase) || name.Equals("power_performance", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(() => ShowPowerModeAlert(WindowsPowerMode.BestPerformance));
                return;
            }
            if (name.Equals("lyrics", StringComparison.OrdinalIgnoreCase) || name.Equals("music", StringComparison.OrdinalIgnoreCase))
            {
                string artist = parts.Length > 1 ? parts[1].Trim() : "Alec Benjamin";
                string title = parts.Length > 2 ? parts[2].Trim() : "Let Me Down Slowly";
                int posSec = parts.Length > 3 && int.TryParse(parts[3].Trim(), out int p) ? p : 45;
                string app = parts.Length > 4 ? parts[4].Trim() : "Media Player";

                Dispatcher.Invoke(() =>
                {
                    _mediaManager.SimulateTrack(artist, title, TimeSpan.FromSeconds(posSec), null, app);
                    if (name.Equals("lyrics", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_activeCategory != IslandCategory.LiveLyrics)
                        {
                            ToggleLiveLyrics();
                        }
                    }
                });
                return;
            }
            if (name.Equals("lyrics_toggle", StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.Invoke(ToggleLiveLyrics);
                return;
            }
            if (name.Equals("lyrics_lead", StringComparison.OrdinalIgnoreCase))
            {
                if (parts.Length > 1 && double.TryParse(parts[1].Trim(), out double leadMs))
                {
                    _lyricsService.SetLeadTime(leadMs);
                }
                return;
            }
            if (name.Equals("notif", StringComparison.OrdinalIgnoreCase) || name.Equals("notification", StringComparison.OrdinalIgnoreCase))
            {
                string app = parts.Length > 1 ? parts[1].Trim() : "Blinkit";
                string title = parts.Length > 2 ? parts[2].Trim() : app;
                string msg = parts.Length > 3 ? parts[3].Trim().Replace("\\n", "\n") : "Steal deals at Winter Sale 👇 • ✨ GO24 Steel Insulated Coffee Mug @ ₹̵8̵4̵9̵ ₹649\n✨ Femora Tea Cup Set @ ₹̵8̵5̵0̵ ₹729";
                Dispatcher.Invoke(() =>
                {
                    var notif = new IslandNotification
                    {
                        AppName = app,
                        Title = title,
                        Message = msg,
                        ReceivedTime = DateTime.Now
                    };
                    OnNotificationReceived(notif);
                });
                return;
            }

            int? battery = null;
            if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int b))
            {
                battery = b;
            }

            Dispatcher.Invoke(() =>
            {
                _bluetoothService.SimulateConnection(name, battery);
            });
        }
        catch (Exception ex)
        {
            App.Log($"HandleTriggerFile error: {ex.Message}");
        }
    }

    private static BitmapImage? _cachedHeadsetIcon;
    private static BitmapImage? _cachedPhoneIcon;
    private static BitmapImage? _cachedBluetoothLogo;

    private static ImageSource? GetBluetoothDeviceIcon(BluetoothDeviceKind kind)
    {
        try
        {
            if (kind == BluetoothDeviceKind.Smartphone)
            {
                _cachedPhoneIcon ??= new BitmapImage(new Uri("pack://application:,,,/Resources/mobile_icon.png", UriKind.Absolute));
                return _cachedPhoneIcon;
            }
            else if (kind == BluetoothDeviceKind.AudioHeadset)
            {
                _cachedHeadsetIcon ??= new BitmapImage(new Uri("pack://application:,,,/Resources/headphones_icon.png", UriKind.Absolute));
                return _cachedHeadsetIcon;
            }
            else
            {
                _cachedBluetoothLogo ??= new BitmapImage(new Uri("pack://application:,,,/Resources/bluetooth_logo.png", UriKind.Absolute));
                return _cachedBluetoothLogo;
            }
        }
        catch
        {
            try
            {
                string relPath = kind switch
                {
                    BluetoothDeviceKind.Smartphone => "Resources/mobile_icon.png",
                    BluetoothDeviceKind.AudioHeadset => "Resources/headphones_icon.png",
                    _ => "Resources/bluetooth_logo.png"
                };
                string fullPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relPath);
                if (System.IO.File.Exists(fullPath))
                {
                    return new BitmapImage(new Uri(fullPath, UriKind.Absolute));
                }
            }
            catch { }
        }
        return null;
    }

    private void OnWifiActivityStateChanged(WifiActivityState state)
    {
        Dispatcher.Invoke(() =>
        {
            bool wasActive = _isWifiConnected || _isHotspotActive;
            bool nowActive = state.IsWifiConnected || state.IsHotspotActive;

            // Detect if this is a fresh connection event:
            // 1) Wi-Fi transitioned from disconnected to connected, OR connected to a new/different Wi-Fi SSID
            // 2) Hotspot transitioned from off to on, OR a new device connected to the hotspot
            bool isNewWifiConnection = state.IsWifiConnected && (!_isWifiConnected || !string.Equals(_lastWifiNetworkName, state.WifiNetworkName, StringComparison.OrdinalIgnoreCase));
            bool isNewHotspotActivation = state.IsHotspotActive && !_isHotspotActive;
            bool isNewHotspotConnection = state.IsHotspotActive && _isHotspotActive && state.HotspotClientCount > _lastHotspotClientCount;
            bool shouldTriggerAlert = isNewWifiConnection || isNewHotspotActivation || isNewHotspotConnection;

            _isWifiConnected = state.IsWifiConnected;
            _isHotspotActive = state.IsHotspotActive;
            _lastWifiNetworkName = state.WifiNetworkName;
            _lastHotspotClientCount = state.HotspotClientCount;

            CompactWifiLayout.Visibility = state.IsHotspotActive ? Visibility.Collapsed : Visibility.Visible;
            CompactHotspotLayout.Visibility = state.IsHotspotActive ? Visibility.Visible : Visibility.Collapsed;
            CompactWifiIcon.Visibility = state.IsHotspotActive ? Visibility.Collapsed : Visibility.Visible;
            CompactHotspotIcon.Visibility = state.IsHotspotActive ? Visibility.Visible : Visibility.Collapsed;
            CompactHotspotCountText.Text = state.HotspotClientCount.ToString();

            string networkTooltip = state.IsHotspotActive
                ? state.HotspotClientCount > 0
                    ? $"Hotspot device: {state.HotspotClientName ?? "Device connected"}" +
                      (string.IsNullOrWhiteSpace(state.WifiNetworkName) ? string.Empty : $"\nWi-Fi: {state.WifiNetworkName}")
                    : "Windows mobile hotspot is active"
                : state.IsWifiConnected && !string.IsNullOrWhiteSpace(state.WifiNetworkName)
                    ? $"Connected to {state.WifiNetworkName}"
                    : "Connected to Wi-Fi";

            if (state.IsHotspotActive && state.HotspotClientCount > 0)
            {
                string connectedName = string.IsNullOrWhiteSpace(state.HotspotClientName)
                    ? "Device connected"
                    : state.HotspotClientName;
                int additionalDevices = state.HotspotClientCount - 1;
                CompactWifiStatusText.Text = additionalDevices > 0
                    ? $"{connectedName} +{additionalDevices}"
                    : connectedName;
            }
            else if (state.IsWifiConnected && !string.IsNullOrWhiteSpace(state.WifiNetworkName))
            {
                CompactWifiStatusText.Text = state.WifiNetworkName;
            }
            else
            {
                CompactWifiStatusText.Text = state.IsHotspotActive ? "Hotspot On" : "Wi-Fi connected";
            }

            CompactWifiView.ToolTip = networkTooltip;

            if (!_hasObservedInitialWifiState)
            {
                _hasObservedInitialWifiState = true;
                if (nowActive)
                {
                    TriggerWifiConnectedAlert(CompactWifiStatusText.Text, state.IsHotspotActive);
                }
            }
            else if (shouldTriggerAlert)
            {
                TriggerWifiConnectedAlert(CompactWifiStatusText.Text, state.IsHotspotActive);
            }
            else if (!nowActive)
            {
                DismissWifiAlert();
            }

            foreach (WifiNetworkGlyph glyph in new[]
                     { MediaWifiStatusGlyph, TimerWifiStatusGlyph, VoiceWifiStatusGlyph, ScreenRecordingWifiStatusGlyph, ClockWifiStatusGlyph })
            {
                glyph.IsHotspot = state.IsHotspotActive;
                glyph.ToolTip = networkTooltip;
                glyph.Visibility = IsWifiActivityActive ? Visibility.Visible : Visibility.Collapsed;
            }

            UpdateCompactViewVisibility();
            if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
        });
    }

    private void SetWifiActivityAnimation(bool active)
    {
        if (_isWifiAnimationActive == active) return;
        _isWifiAnimationActive = active;

        UIElement[] signalParts =
        {
            CompactWifiIcon,
            CompactHotspotIcon,
            MediaWifiStatusGlyph,
            ClockWifiStatusGlyph,
            TimerWifiStatusGlyph,
            VoiceWifiStatusGlyph,
            ScreenRecordingWifiStatusGlyph
        };

        if (!active)
        {
            foreach (UIElement part in signalParts)
            {
                if (part == null) continue;
                try
                {
                    part.BeginAnimation(OpacityProperty, null);
                    part.Opacity = 1.0;
                }
                catch { }
            }
            return;
        }

        TimeSpan[] offsets =
        {
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(140),
            TimeSpan.FromMilliseconds(280),
            TimeSpan.FromMilliseconds(420)
        };

        for (int i = 0; i < signalParts.Length; i++)
        {
            var part = signalParts[i];
            if (part == null) continue;

            try
            {
                part.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.35,
                    TimeSpan.FromMilliseconds(520))
                {
                    BeginTime = offsets[i % offsets.Length],
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
            }
            catch (Exception ex)
            {
                App.Log($"SetWifiActivityAnimation error on index {i}: {ex.Message}");
            }
        }
    }

    private void OnBluetoothDeviceConnected(BluetoothDeviceInfo dev)
    {
        if (!_settingsService.Current.EnableBluetooth)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            App.Log($"OnBluetoothDeviceConnected: Name='{dev.Name}', Kind={dev.DeviceKind}, Battery={dev.BatteryPercent}%");
            ShowDockSmooth();
            WindowHelper.EnsureTopMost(this);

            _activeBluetoothDevice = dev;
            _isBluetoothAlertActive = true;
            _bluetoothAlertTimer.Stop();
            _bluetoothHoverCollapseTimer.Stop();

            ClearTemporaryAlerts(keepBluetooth: true);

            // Set device icon (Smartphone, Headphones, or Bluetooth Logo)
            var iconSource = GetBluetoothDeviceIcon(dev.DeviceKind);
            CompactBluetoothIcon.Source = iconSource;
            ExpandedBluetoothIcon.Source = iconSource;

            // Populate compact glimpse UI (Bluetooth/device icon + device name)
            CompactBluetoothDeviceName.Text = dev.Name;
            CompactBluetoothDeviceName.Visibility = Visibility.Visible;

            // Populate expanded UI (Bluetooth/device icon + "Connected" + "[Device] ready to use" + Battery Cell)
            ExpandedBluetoothTitleText.Text = $"{dev.Name} ready to use";
            UpdateBluetoothBatteryCell(dev.BatteryPercent);

            // Play the smooth 2-tone chime
            BluetoothWatcherService.PlayConnectionChime();

            // If dock is currently expanded into another category, collapse it back to compact view
            if (_isExpanded && _activeCategory != IslandCategory.BluetoothDevice)
            {
                _isExpanded = false;
                ExpandedContainer.Visibility = Visibility.Collapsed;
                CompactView.Visibility = Visibility.Visible;
                CompactView.Opacity = 1.0;
            }

            UpdateCompactViewVisibility();

            CompactBluetoothView.Opacity = 0.0;
            CompactBluetoothView.Visibility = Visibility.Visible;

            if (!_isExpanded)
            {
                AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
            }

            var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
            CompactBluetoothView.BeginAnimation(OpacityProperty, fadeIn);

            // Short glimpse stays for 5 seconds then collapses unless hovered
            _bluetoothAlertTimer.Start();
        });
    }

    private void OnBluetoothDeviceDisconnected(BluetoothDeviceInfo dev)
    {
        Dispatcher.Invoke(() =>
        {
            if (_activeBluetoothDevice?.Id == dev.Id || string.Equals(_activeBluetoothDevice?.Name, dev.Name, StringComparison.OrdinalIgnoreCase))
            {
                _bluetoothAlertTimer.Stop();
                _bluetoothHoverCollapseTimer.Stop();
                if (_isExpanded && _activeCategory == IslandCategory.BluetoothDevice)
                {
                    _isBluetoothAlertActive = false;
                    _activeBluetoothDevice = null;
                    CollapseDock();
                }
                else if (_isBluetoothAlertActive)
                {
                    _isBluetoothAlertActive = false;
                    _activeBluetoothDevice = null;
                    UpdateCompactViewVisibility();
                }
            }
        });
    }

    private void UpdateBluetoothBatteryCell(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        string percentStr = $"{clamped}%";
        ExpandedBluetoothBatteryPercentText.Text = percentStr;
        CompactBluetoothBatteryPercentText.Text = percentStr;

        // Dynamic battery colors: Red (<=10%), Amber (<=20%), Green (>20%)
        SolidColorBrush fillBrush;
        if (clamped <= 10)
        {
            fillBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
        }
        else if (clamped <= 20)
        {
            fillBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
        }
        else
        {
            fillBrush = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
        }

        ExpandedBluetoothBatteryPercentText.Foreground = fillBrush;
        ExpandedBluetoothBatteryFill.Background = fillBrush;
        ExpandedBluetoothBatteryFill.Width = Math.Max(2.5, (clamped / 100.0) * 22.0);

        CompactBluetoothBatteryPercentText.Foreground = fillBrush;
        CompactBluetoothBatteryFill.Background = fillBrush;
        CompactBluetoothBatteryFill.Width = Math.Max(2.0, (clamped / 100.0) * 18.0);
    }

    private void CompactBluetoothView_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _bluetoothAlertTimer.Stop();
        _bluetoothHoverCollapseTimer.Stop();
        ExpandDock(IslandCategory.BluetoothDevice);
    }

    private void ViewBluetoothDevice_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });
        }
        catch { }
    }

    private void OnChargingConnected()
    {
        if (!_settingsService.Current.EnableBatteryAndPower)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            ShowBatteryAlert(BatteryAlertType.Charging);
        });
    }

    private void OnBatteryAlert(BatteryAlertType alertType)
    {
        if (!_settingsService.Current.EnableBatteryAndPower)
        {
            return;
        }

        Dispatcher.Invoke(() =>
        {
            ShowBatteryAlert(alertType);
        });
    }

    public void ShowChargingAnimation() => ShowBatteryAlert(BatteryAlertType.Charging);

    public void ShowBatteryAlert(BatteryAlertType alertType)
    {
        if (!_settingsService.Current.EnableBatteryAndPower) return;
        ClearTemporaryAlerts(keepCharging: true);
        _isChargingAlertActive = true;
        _chargingAlertTimer.Stop();

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        int percent = Math.Clamp(_powerService.BatteryPercent, 1, 100);
        CompactChargingText.Text = $"{percent}%";

        // Battery fill calculation (inner capsule usable width is 31px)
        double targetFillWidth = Math.Max(3.0, (percent / 100.0) * 31.0);

        Color glowColor;
        SolidColorBrush fillBrush;
        SolidColorBrush backBrush;
        SolidColorBrush borderBrush;

        switch (alertType)
        {
            case BatteryAlertType.LowBattery:
                CompactBatteryAlertTitle.Text = "Low Battery";
                CompactBatteryAlertTitle.FontWeight = FontWeights.Bold;
                CompactChargingText.Foreground = new SolidColorBrush(Color.FromRgb(255, 69, 58)); // #FF453A Red
                fillBrush = new SolidColorBrush(Color.FromRgb(255, 69, 58));
                backBrush = new SolidColorBrush(Color.FromArgb(180, 53, 22, 22)); // #351616
                borderBrush = new SolidColorBrush(Color.FromArgb(200, 80, 36, 36));
                glowColor = Color.FromRgb(255, 69, 58);
                break;

            case BatteryAlertType.Unplugged:
                CompactBatteryAlertTitle.Text = "Unplugged";
                CompactBatteryAlertTitle.FontWeight = FontWeights.Bold;
                CompactChargingText.Foreground = new SolidColorBrush(Color.FromRgb(199, 199, 204)); // #C7C7CC
                fillBrush = new SolidColorBrush(Color.FromRgb(142, 142, 147)); // #8E8E93 Silver/Grey
                backBrush = new SolidColorBrush(Color.FromArgb(180, 44, 44, 46)); // #2C2C2E
                borderBrush = new SolidColorBrush(Color.FromArgb(200, 72, 72, 74));
                glowColor = Colors.Black;
                break;

            case BatteryAlertType.PowerSaver:
                CompactBatteryAlertTitle.Text = "Power Saver";
                CompactBatteryAlertTitle.FontWeight = FontWeights.Bold;
                CompactChargingText.Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 10)); // #FFD60A Apple Yellow
                fillBrush = new SolidColorBrush(Color.FromRgb(255, 214, 10));
                backBrush = new SolidColorBrush(Color.FromArgb(180, 53, 48, 16)); // #353010
                borderBrush = new SolidColorBrush(Color.FromArgb(200, 80, 72, 28));
                glowColor = Color.FromRgb(255, 214, 10);
                break;

            case BatteryAlertType.Charging:
            default:
                CompactBatteryAlertTitle.Text = "Charging";
                CompactBatteryAlertTitle.FontWeight = FontWeights.Normal;
                CompactChargingText.Foreground = new SolidColorBrush(Color.FromRgb(48, 209, 88)); // #30D158 Apple Green
                fillBrush = new SolidColorBrush(Color.FromRgb(48, 209, 88));
                backBrush = new SolidColorBrush(Color.FromRgb(22, 53, 25)); // #163519
                borderBrush = new SolidColorBrush(Color.FromRgb(36, 80, 40));
                glowColor = Color.FromRgb(48, 209, 88);
                break;
        }

        CompactChargingBatteryBack.Background = backBrush;
        CompactChargingBatteryBack.BorderBrush = borderBrush;
        CompactChargingBatteryFill.Background = fillBrush;
        CompactChargingBatteryCap.Background = borderBrush;

        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        UpdateCompactViewVisibility();

        CompactChargingView.Opacity = 0.0;
        CompactChargingView.Visibility = Visibility.Visible;

        // Ambient glow
        if (alertType == BatteryAlertType.Unplugged)
        {
            IslandShadowEffect.Color = _themeService.IsDarkTheme ? Colors.Black : Color.FromArgb(255, 60, 60, 70);
            IslandShadowEffect.Opacity = _themeService.IsDarkTheme ? 0.55 : 0.25;
            IslandShadowEffect.BlurRadius = _themeService.IsDarkTheme ? 22 : 18;
        }
        else
        {
            IslandShadowEffect.Color = glowColor;
            IslandShadowEffect.Opacity = 0.38;
            IslandShadowEffect.BlurRadius = 24;
        }

        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactChargingView.BeginAnimation(OpacityProperty, fadeIn);

        var fillAnim = new DoubleAnimation(0.0, targetFillWidth, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
        };
        CompactChargingBatteryFill.BeginAnimation(WidthProperty, fillAnim);

        _chargingAlertTimer.Interval = TimeSpan.FromSeconds(3.5);
        _chargingAlertTimer.Start();
    }

    private void CompactChargingView_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:powersleep") { UseShellExecute = true });
        }
        catch { }
    }

    private int _testBatteryAlertIndex = 0;
    private void CompactChargingPill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var alerts = new[] { BatteryAlertType.LowBattery, BatteryAlertType.Unplugged, BatteryAlertType.PowerSaver, BatteryAlertType.Charging };
        ShowBatteryAlert(alerts[_testBatteryAlertIndex % alerts.Length]);
        _testBatteryAlertIndex++;
    }

    private void SystemEvents_SessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        App.Log($"SystemEvents_SessionSwitch: Reason={e.Reason}");
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
        {
            Dispatcher.Invoke(() =>
            {
                RefreshOnWake();
                TriggerUnlockAnimation();
            });

            Task.Delay(400).ContinueWith(_ => Dispatcher.Invoke(RefreshOnWake));
            Task.Delay(1200).ContinueWith(_ => Dispatcher.Invoke(RefreshOnWake));
        }
        else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
        {
            Dispatcher.Invoke(() =>
            {
                TriggerLockAnimation();
            });
        }
    }

    private void SystemEvents_PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        App.Log($"SystemEvents_PowerModeChanged: Mode={e.Mode}");
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
        {
            Dispatcher.Invoke(RefreshOnWake);

            // Staggered post-wake re-checks to guarantee proper positioning as display drivers wake up
            Task.Delay(400).ContinueWith(_ => Dispatcher.Invoke(RefreshOnWake));
            Task.Delay(1200).ContinueWith(_ => Dispatcher.Invoke(RefreshOnWake));
        }
    }

    private void RefreshOnWake()
    {
        App.Log("Waking from sleep / power resume: refreshing layout, window position and services");
        PositionWindow();
        WindowHelper.EnsureTopMost(this);
        _appStateTracker.CheckNow();
        UpdateClock();
        OnPowerStatusChanged();
        UpdateNightModePillVisibility();
        UpdateCompactViewVisibility();
        if (CanAutoShowDock && (IslandContainer.Visibility != Visibility.Visible || IslandContainer.Opacity < 0.1))
        {
            ShowDockSmooth();
        }
    }

    private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            App.Log("DisplaySettingsChanged: re-aligning dock to primary monitor");
            PositionWindow();
            WindowHelper.EnsureTopMost(this);
        });
    }

    public void TriggerUnlockAnimation()
    {
        if (!_settingsService.Current.EnableSystemStatus) return;
        _isUnlockAlertActive = true;
        _unlockAlertTimer.Stop();

        if (_isNightModeAlertActive)
        {
            _isNightModeAlertActive = false;
            _nightModeAlertTimer.Stop();
            CompactNightModeView.Visibility = Visibility.Collapsed;
        }

        // If currently expanded, collapse into compact notch
        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        // Hide other compact views and activate unlock view
        CompactClockView.Visibility = Visibility.Collapsed;
        CompactMediaView.Visibility = Visibility.Collapsed;
        CompactNotificationView.Visibility = Visibility.Collapsed;
        CompactChargingView.Visibility = Visibility.Collapsed;
        CompactUnlockView.Opacity = 0.0;
        CompactUnlockView.Visibility = Visibility.Visible;

        // Reset shackle transforms to initial closed/locked position (Locked state from image)
        LockShackleTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        LockShackleTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        LockShackleRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        LockShackleTranslate.X = 0;
        LockShackleTranslate.Y = 0;
        LockShackleRotate.Angle = 0;

        // Animate island container width to 210.0 (compact height 36.0)
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);

        // Smooth fade-in of the unlock view in fully locked state
        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactUnlockView.BeginAnimation(OpacityProperty, fadeIn);

        // Transition from Locked to Unlocked:
        // 1. Shackle lifts cleanly up out of the padlock body
        var liftAnim = new DoubleAnimation
        {
            From = 0.0,
            To = -4.5,
            Duration = TimeSpan.FromMilliseconds(220),
            BeginTime = TimeSpan.FromMilliseconds(250),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        // 2. Shackle swings/rotates smoothly outward into open unlocked position
        var rotateAnim = new DoubleAnimation
        {
            From = 0.0,
            To = 42.0,
            Duration = TimeSpan.FromMilliseconds(280),
            BeginTime = TimeSpan.FromMilliseconds(320),
            EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut }
        };

        LockShackleTranslate.BeginAnimation(TranslateTransform.YProperty, liftAnim);
        LockShackleRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);

        // Stay on screen for 2.8 seconds, then fade out smoothly
        _unlockAlertTimer.Interval = TimeSpan.FromSeconds(2.8);
        _unlockAlertTimer.Start();
    }

    public void TriggerLockAnimation()
    {
        if (!_settingsService.Current.EnableSystemStatus) return;
        _isUnlockAlertActive = true;
        _unlockAlertTimer.Stop();

        // If currently expanded, collapse into compact notch
        if (_isExpanded)
        {
            _isExpanded = false;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            CompactView.Visibility = Visibility.Visible;
            CompactView.Opacity = 1.0;
        }

        // Hide other compact views and activate lock view
        CompactClockView.Visibility = Visibility.Collapsed;
        CompactMediaView.Visibility = Visibility.Collapsed;
        CompactNotificationView.Visibility = Visibility.Collapsed;
        CompactChargingView.Visibility = Visibility.Collapsed;
        CompactUnlockView.Opacity = 0.0;
        CompactUnlockView.Visibility = Visibility.Visible;

        // Start shackle in open unlocked position (unlocked arch)
        LockShackleTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        LockShackleRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        LockShackleTranslate.Y = -4.5;
        LockShackleRotate.Angle = 42.0;

        // Animate island container width to 210.0
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);

        // Smooth fade-in
        var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160));
        CompactUnlockView.BeginAnimation(OpacityProperty, fadeIn);

        // Transition from Unlocked to Locked:
        // 1. Shackle rotates back from open (42 deg) to straight (0 deg)
        var rotateCloseAnim = new DoubleAnimation
        {
            From = 42.0,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(220),
            BeginTime = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };

        // 2. Shackle drops securely into the lock body (-4.5 to 0)
        var dropAnim = new DoubleAnimation
        {
            From = -4.5,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(160),
            BeginTime = TimeSpan.FromMilliseconds(420),
            EasingFunction = new BounceEase { Bounces = 1, Bounciness = 2, EasingMode = EasingMode.EaseOut }
        };

        LockShackleRotate.BeginAnimation(RotateTransform.AngleProperty, rotateCloseAnim);
        LockShackleTranslate.BeginAnimation(TranslateTransform.YProperty, dropAnim);

        _unlockAlertTimer.Interval = TimeSpan.FromSeconds(2.5);
        _unlockAlertTimer.Start();
    }

    private static void PlayUnlockSound()
    {
        try
        {
            string soundPath = GetOrGenerateUnlockSound();
            if (!string.IsNullOrEmpty(soundPath) && System.IO.File.Exists(soundPath))
            {
                // Play exclusively through built-in device speakers (bypassing headphones/AirPods/Bluetooth)
                SpeakerAudioService.PlayUnlockSoundOnSpeakers(soundPath);
            }
        }
        catch (Exception ex)
        {
            App.Log($"PlayUnlockSound error: {ex.Message}");
        }
    }

    private static string GetOrGenerateUnlockSound()
    {
        try
        {
            string wavPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "unlock_click.wav");
            if (!System.IO.File.Exists(wavPath))
            {
                int sampleRate = 44100;
                double duration = 0.07;
                int sampleCount = (int)(sampleRate * duration);
                byte[] wavData = new byte[44 + sampleCount * 2];

                System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(wavData, 0);
                BitConverter.GetBytes(wavData.Length - 8).CopyTo(wavData, 4);
                System.Text.Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wavData, 8);
                BitConverter.GetBytes(16).CopyTo(wavData, 16);
                BitConverter.GetBytes((short)1).CopyTo(wavData, 20);
                BitConverter.GetBytes((short)1).CopyTo(wavData, 22);
                BitConverter.GetBytes(sampleRate).CopyTo(wavData, 24);
                BitConverter.GetBytes(sampleRate * 2).CopyTo(wavData, 28);
                BitConverter.GetBytes((short)2).CopyTo(wavData, 32);
                BitConverter.GetBytes((short)16).CopyTo(wavData, 34);
                System.Text.Encoding.ASCII.GetBytes("data").CopyTo(wavData, 36);
                BitConverter.GetBytes(sampleCount * 2).CopyTo(wavData, 40);

                for (int i = 0; i < sampleCount; i++)
                {
                    double t = (double)i / sampleRate;
                    double val = 0.0;
                    if (t < 0.012)
                    {
                        double env1 = Math.Exp(-t * 700.0);
                        val += env1 * Math.Sin(2.0 * Math.PI * 2600.0 * t) * 0.40;
                    }
                    if (t >= 0.014 && t < 0.065)
                    {
                        double t2 = t - 0.014;
                        double env2 = Math.Exp(-t2 * 200.0);
                        val += env2 * (Math.Sin(2.0 * Math.PI * 1800.0 * t2) * 0.70 + Math.Sin(2.0 * Math.PI * 3400.0 * t2) * 0.35);
                    }
                    short s16 = (short)Math.Clamp(val * 28000.0, -32767.0, 32767.0);
                    BitConverter.GetBytes(s16).CopyTo(wavData, 44 + i * 2);
                }

                System.IO.File.WriteAllBytes(wavPath, wavData);
            }
            return wavPath;
        }
        catch
        {
            string nav = @"C:\Windows\Media\Windows Navigation Start.wav";
            if (System.IO.File.Exists(nav)) return nav;
            return @"C:\Windows\Media\Windows Unlock.wav";
        }
    }

    private void OnPowerStatusChanged()
    {
        Dispatcher.Invoke(() =>
        {
            CompactBatteryPercentText.Text = $"{_powerService.BatteryPercent}%";
            CompactChargingPill.Visibility = _settingsService.Current.EnableBatteryAndPower && _powerService.IsCharging
                ? Visibility.Visible : Visibility.Collapsed;

            if (_powerService.HasBattery)
            {
                BatteryDeviceName.Text = $"PC Battery ({_powerService.BatteryPercent}%)";
            }

            if (_isChargingAlertActive)
            {
                CompactChargingText.Text = $"{_powerService.BatteryPercent}%";
                double fillWidth = Math.Max(3.0, (_powerService.BatteryPercent / 100.0) * 31.0);
                CompactChargingBatteryFill.Width = fillWidth;
            }
            else if (!_isExpanded && !(_mediaManager?.CurrentTrack?.HasMedia ?? false))
            {
                AnimateCompactActivityState();
            }
        });
    }

    private bool _timerCommandPending;
    private string? _presentedClockTimer;
    private bool _presentedTimerRunning;
    private bool _presentedTimerActive;

    private void OnFocusTimerTick() => Dispatcher.Invoke(RefreshTimerPresentation);

    private void CompactLiveTimerView_MouseEnter(object sender, MouseEventArgs e)
    {
        _timerHoverExitTimer.Stop();
        if (_settingsService.Current.AutoExpandOnHover) SetTimerHover(true);
    }

    private void CompactLiveTimerView_MouseLeave(object sender, MouseEventArgs e) => ScheduleTimerHoverExit();

    private void ScheduleTimerHoverExit()
    {
        if (_isTimerHovered && !_timerHoverExitTimer.IsEnabled) _timerHoverExitTimer.Start();
    }

    private void SetTimerHover(bool hovered)
    {
        if (_isTimerHovered == hovered) return;
        _isTimerHovered = hovered;
        UpdateTimerHoverPresentation();
    }

    private bool IsDisplayedTimerPaused =>
        _windowsClockService.ActiveTimer is { } clockTimer ? !clockTimer.IsRunning
            : !_focusService.IsRunning && _focusService.Remaining > TimeSpan.Zero;

    private void UpdateTimerHoverPresentation(bool animate = true)
    {
        bool showControls = IsAnyTimerActive && (_isTimerHovered || IsDisplayedTimerPaused || _timerCommandPending);
        CompactTimerControlsPanel.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;
        CompactTimerBackgroundIcon.Visibility = showControls ? Visibility.Collapsed : Visibility.Visible;
        CompactTimerLabel.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;
        if (animate) AnimateCompactActivityState();
    }

    private async Task HandleTimerCommandAsync(FrameworkElement source, bool cancel)
    {
        if (_timerCommandPending || !IsAnyTimerActive) return;

        if (_windowsClockService.ActiveTimer is { } clockTimer)
        {
            SetTimerCommandPending(true);
            try
            {
                if (!await _windowsClockService.ControlActiveTimerAsync(clockTimer, cancel))
                {
                    await Dispatcher.InvokeAsync(() => ShowControlFeedback(source, "Open the Timer page in Windows Clock and try again."));
                }
            }
            finally
            {
                await Dispatcher.InvokeAsync(() => SetTimerCommandPending(false));
            }
        }
        else if (cancel)
        {
            _focusService.Stop();
        }
        else if (_focusService.IsRunning)
        {
            _focusService.Pause();
        }
        else
        {
            _focusService.Resume();
        }
    }

    private void SetTimerCommandPending(bool pending)
    {
        _timerCommandPending = pending;
        CompactTimerPauseBtn.IsEnabled = CompactTimerCancelBtn.IsEnabled =
            FocusToggleButton.IsEnabled = FocusCancelButton.IsEnabled =
            MultiOpTimerToggleBtn.IsEnabled = MultiOpTimerCancelBtn.IsEnabled = !pending;
        UpdateTimerHoverPresentation();
    }

    private static void ShowControlFeedback(FrameworkElement source, string message)
    {
        if (!source.IsVisible) return;

        var feedback = new System.Windows.Controls.ToolTip
        {
            Content = message,
            PlacementTarget = source,
            IsOpen = true
        };
        var dismiss = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        dismiss.Tick += (_, _) =>
        {
            dismiss.Stop();
            feedback.IsOpen = false;
        };
        dismiss.Start();
    }

    private async void CompactTimerPauseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await HandleTimerCommandAsync((FrameworkElement)sender, cancel: false);
    }

    private async void CompactTimerCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await HandleTimerCommandAsync((FrameworkElement)sender, cancel: true);
    }

    private void AnimateCompactActivityState()
    {
        if (_isExpanded) return;
        CompactView.Height = CurrentCompactHeight;
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
    }

    private void OnWindowsClockTimerChanged(WindowsClockTimerInfo? info)
    {
        if (!_settingsService.Current.EnableTimersAndAlarms) return;

        if (info != null && _presentedClockTimer == null)
        {
            if (_isExpanded && _activeCategory == IslandCategory.IdleClockWeather)
            {
                CollapseDock();
            }
            ShowDockSmooth();
        }

        RefreshTimerPresentation();
    }

    private void RefreshTimerPresentation()
    {
        var clockTimer = _windowsClockService.ActiveTimer;
        bool active = IsAnyTimerActive;
        bool running = clockTimer?.IsRunning ?? _focusService.IsRunning;
        bool refreshLayout = _presentedTimerActive != active || _presentedTimerRunning != running ||
            _presentedClockTimer != clockTimer?.Key;
        _presentedTimerActive = active;
        _presentedTimerRunning = running;
        _presentedClockTimer = clockTimer?.Key;

        UpdateTimerPillCountdown();

        if (_isExpanded && _activeCategory == IslandCategory.FocusTimer && !IsAnyTimerActive)
        {
            CollapseDock();
        }
        else if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
        {
            if (refreshLayout)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
            else if (active)
            {
                MultiOpTimerCountdown.Text = $"{FocusCountdownText.Text} remaining";
            }
        }

        if (refreshLayout)
        {
            UpdateTimerHoverPresentation(animate: false);
            UpdateCompactViewVisibility();
        }
    }

    private static string FormatRemainingTime(TimeSpan remaining, bool roundUp = false)
    {
        double secondsToDisplay = roundUp ? Math.Ceiling(remaining.TotalSeconds) : remaining.TotalSeconds;
        int totalSeconds = remaining > TimeSpan.Zero ? Math.Max(1, (int)secondsToDisplay) : 0;
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;

        return hours > 0
            ? $"{hours}:{minutes:D2}:{seconds:D2}"
            : $"{minutes:D2}:{seconds:D2}";
    }

    private void UpdateTimerPillCountdown()
    {
        var clockTimer = _windowsClockService.ActiveTimer;
        string formatted = FormatRemainingTime(clockTimer?.RemainingTime ?? _focusService.Remaining, roundUp: clockTimer == null);
        bool paused = IsDisplayedTimerPaused;
        string action = paused ? "Resume" : "Pause";

        FocusCountdownText.Text = formatted;
        CompactLiveTimerCountdownText.Text = formatted;
        DetachedTimerCountdownText.Text = formatted;
        if (Equals(FocusToggleButton.Content, action) && CompactTimerPauseBtn.ToolTip is string tooltip &&
            tooltip == $"{action} timer") return;

        FocusToggleButton.Content = action;
        CompactTimerPauseBar1.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        CompactTimerPauseBar2.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        CompactTimerPlayTriangle.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(CompactTimerPauseBtn, $"{action} timer");
        CompactTimerPauseBtn.ToolTip = $"{action} timer";
    }

    private static readonly double[] BaseWaveProfile = { 4.5, 7.5, 13.0, 11.0, 6.0, 13.5, 17.0, 13.0, 7.5, 4.5, 8.0, 12.0, 4.5 };
    private static readonly double[] BarSensitivity = { 0.65, 0.85, 1.25, 1.15, 0.75, 1.30, 1.45, 1.30, 0.85, 0.60, 0.95, 1.20, 0.60 };

    private readonly double[] _currentRecBarHeights = new double[13] { 4.5, 7.5, 13.0, 11.0, 6.0, 13.5, 17.0, 13.0, 7.5, 4.5, 8.0, 12.0, 4.5 };
    private readonly double[] _targetRecBarHeights = new double[13] { 4.5, 7.5, 13.0, 11.0, 6.0, 13.5, 17.0, 13.0, 7.5, 4.5, 8.0, 12.0, 4.5 };
    private double _recWavePhase = 0.0;
    private DispatcherTimer? _recordingWaveformTimer;

    private void StartRecordingWaveformAnimation()
    {
        if (_recordingWaveformTimer == null)
        {
            _recordingWaveformTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(25) // ~40 FPS high-refresh render loop
            };
            _recordingWaveformTimer.Tick += OnRecordingWaveformTick;
        }

        if (!_recordingWaveformTimer.IsEnabled)
        {
            _recordingWaveformTimer.Start();
        }
    }

    private void StopRecordingWaveformAnimation()
    {
        _recordingWaveformTimer?.Stop();
    }

    private void OnRecordingWaveformTick(object? sender, EventArgs e)
    {
        if (!IsVoiceRecordingActive && !IsScreenRecordingActive)
        {
            StopRecordingWaveformAnimation();
            return;
        }

        // 1. Voice recording ribbon waveform bars (Smooth horizontal wave matching iOS/macOS)
        if (IsVoiceRecordingActive)
        {
            Border[] voiceBars =
            {
                RecBar1, RecBar2, RecBar3, RecBar4, RecBar5, RecBar6, RecBar7, RecBar8, RecBar9, RecBar10,
                RecBar11, RecBar12, RecBar13, RecBar14, RecBar15, RecBar16, RecBar17, RecBar18, RecBar19, RecBar20
            };
            bool showExtended = _isVoiceRecHovered || _voiceRecordingService.IsPaused;
            for (int i = 13; i < voiceBars.Length; i++)
            {
                voiceBars[i].Visibility = showExtended ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_voiceRecordingService.IsPaused)
            {
                foreach (var bar in voiceBars)
                {
                    bar.Height = 2.8;
                }
            }
            else
            {
                _recWavePhase += 0.14;
                float peak = Math.Clamp(_voiceRecordingService.GetCurrentPeak() * 2.4f, 0.0f, 1.0f);
                int count = showExtended ? voiceBars.Length : 13;
                for (int i = 0; i < count; i++)
                {
                    double t = count > 1 ? (double)i / (count - 1) : 0.5;
                    double edgeTaper = Math.Sin(Math.PI * t); // tapers gently at ends like reference ribbon
                    double wave = 0.5 + 0.5 * Math.Sin(_recWavePhase - i * 0.42) * Math.Cos(_recWavePhase * 0.45 + i * 0.22);
                    double amplitude = 2.5 + 12.5 * (0.25 + 0.75 * edgeTaper) * (0.35 + 0.65 * wave) * (0.32 + 0.68 * peak);
                    voiceBars[i].Height = Math.Clamp(amplitude, 2.5, 16.0);
                }
            }
        }

        // 2. Screen recording live sound waveform bars (Simple, calm)
        if (IsScreenRecordingActive)
        {
            Border[] screenBars = { ScreenRecBar1, ScreenRecBar2, ScreenRecBar3, ScreenRecBar4, ScreenRecBar5, ScreenRecBar6, ScreenRecBar7, ScreenRecBar8, ScreenRecBar9 };
            if (_screenRecordingService.IsPaused)
            {
                foreach (var bar in screenBars)
                {
                    bar.Height = 3.5;
                }
            }
            else
            {
                double[] baseH = { 4.0, 6.0, 9.0, 12.0, 14.0, 12.0, 9.0, 6.0, 4.0 };
                for (int i = 0; i < screenBars.Length; i++)
                {
                    double wave = 0.5 + 0.5 * Math.Sin(_recWavePhase + i * 0.5);
                    double h = 3.5 + (baseH[i] - 3.5) * (0.5 + 0.5 * wave);
                    screenBars[i].Height = Math.Clamp(h, 3.5, 15.0);
                }
            }
        }
    }

    private static readonly SolidColorBrush CallGreenBrush = new(Color.FromRgb(0x30, 0xD1, 0x58)); // #30D158 Vibrant Call Green
    private static readonly SolidColorBrush RecRedBrush = new(Color.FromRgb(0xFF, 0x3B, 0x30));   // #FF3B30 Recording Red

    private bool _isVoiceRecHovered = false;
    private bool _isScreenRecHovered = false;
    private bool _isTimerHovered = false;
    private bool _isAlarmHovered = false;

    private void OnVoiceRecordingStateChanged(VoiceRecordingInfo info)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableRecordingIndicators) return;
            if (info.IsRecording)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);

                int totalMins = (int)info.Duration.TotalMinutes;
                int secs = info.Duration.Seconds;
                string durStr = info.Duration.Hours > 0
                    ? $"{info.Duration.Hours}:{info.Duration.Minutes:D2}:{secs:D2}"
                    : $"{totalMins:D2}:{secs:D2}";

                RecordingDurationSubtext.Text = $"{durStr} recorded";
                RecordingAppNameText.Text = $"{info.AppName} Recording";

                bool isCall = info.IsCall;
                if (isCall)
                {
                    CompactCallIcon.Visibility = Visibility.Visible;
                    CompactCallDurationText.Visibility = Visibility.Visible;
                    CompactCallDurationText.Text = durStr;
                    CallWaveformBars.Visibility = Visibility.Visible;

                    RecordingWaveformBars.Visibility = Visibility.Collapsed;
                    VoiceRecDottedLine.Visibility = Visibility.Collapsed;
                    CompactRecordingDurationText.Visibility = Visibility.Collapsed;
                    VoiceRecCircleButton.Visibility = Visibility.Collapsed;
                }
                else
                {
                    CompactCallIcon.Visibility = Visibility.Collapsed;
                    CompactCallDurationText.Visibility = Visibility.Collapsed;
                    CallWaveformBars.Visibility = Visibility.Collapsed;

                    CompactRecordingDurationText.Visibility = Visibility.Visible;
                    CompactRecordingDurationText.Text = durStr;
                    CompactRecordingDurationText.Foreground = RecRedBrush;

                    if (info.IsPaused)
                    {
                        // Paused State (Matches media_1795358153445_a216724d.png Image 1):
                        // Left: Flat dotted red line
                        // Center/Right: Duration timer
                        // Far Right: Circular button with white ring and red square
                        RecordingWaveformBars.Visibility = Visibility.Collapsed;
                        VoiceRecDottedLine.Visibility = Visibility.Visible;
                        VoiceRecCircleButton.Visibility = Visibility.Visible;
                        VoiceRecButtonInnerSquare.Visibility = Visibility.Visible;
                        VoiceRecButtonPauseBars.Visibility = Visibility.Collapsed;
                        VoiceRecCircleButton.ToolTip = "Resume Voice Recording";
                    }
                    else
                    {
                        // Active State: Dynamic ribbon red waveform bars on left, duration + white-ring red-square button on hover
                        RecordingWaveformBars.Visibility = Visibility.Visible;
                        VoiceRecDottedLine.Visibility = Visibility.Collapsed;
                        VoiceRecCircleButton.Visibility = _isVoiceRecHovered ? Visibility.Visible : Visibility.Collapsed;
                        VoiceRecButtonInnerSquare.Visibility = Visibility.Visible;
                        VoiceRecButtonPauseBars.Visibility = Visibility.Collapsed;
                        VoiceRecCircleButton.ToolTip = "Pause Recording";
                    }

                    Border[] bars =
                    {
                        RecBar1, RecBar2, RecBar3, RecBar4, RecBar5, RecBar6, RecBar7, RecBar8, RecBar9, RecBar10,
                        RecBar11, RecBar12, RecBar13, RecBar14, RecBar15, RecBar16, RecBar17, RecBar18, RecBar19, RecBar20
                    };
                    foreach (var bar in bars)
                    {
                        bar.Background = RecRedBrush;
                    }
                }

                StartRecordingWaveformAnimation();
                AnimateCompactActivityState();
                if (IsSplitActive && !IsScreenRecordingActive)
                {
                    UpdateDetachedLeftContent();
                }
            }
            else
            {
                StopRecordingWaveformAnimation();
                if (_isExpanded && _activeCategory == IslandCategory.VoiceRecording)
                {
                    CollapseDock();
                }
            }
            UpdateCompactViewVisibility();
            if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
        });
    }

    private void OnScreenRecordingStateChanged(ScreenRecordingInfo info)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableRecordingIndicators) return;
            if (info.IsRecording)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);

                int totalMins = (int)info.Duration.TotalMinutes;
                int secs = info.Duration.Seconds;
                string durStr = info.Duration.Hours > 0
                    ? $"{info.Duration.Hours}:{info.Duration.Minutes:D2}:{secs:D2}"
                    : $"{totalMins:D2}:{secs:D2}";

                CompactScreenRecordingDurationText.Text = durStr;

                if (info.IsPaused)
                {
                    ScreenRecWaveformBars.Visibility = Visibility.Collapsed;
                    ScreenRecDottedLine.Visibility = Visibility.Visible;
                    ScreenRecPlayPauseButton.Visibility = Visibility.Visible;
                    UpdateScreenRecPlayPauseIcon(true);
                    UpdateScreenRecPulseDot(true);
                }
                else
                {
                    ScreenRecWaveformBars.Visibility = Visibility.Visible;
                    ScreenRecDottedLine.Visibility = Visibility.Collapsed;
                    ScreenRecPlayPauseButton.Visibility = _isScreenRecHovered ? Visibility.Visible : Visibility.Collapsed;
                    UpdateScreenRecPlayPauseIcon(false);
                    UpdateScreenRecPulseDot(false);
                }

                StartRecordingWaveformAnimation();
            }
            else
            {
                StopScreenRecPulseDot();
                if (_isExpanded && _activeCategory == IslandCategory.ScreenRecording) CollapseDock();
            }

            UpdateSplitBubbleAnimation(CurrentCompactWidth);
            UpdateCompactViewVisibility();
            if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
        });
    }

    private void CompactScreenRecordingView_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_settingsService.Current.AutoExpandOnHover) return;
        _isScreenRecHovered = true;
        if (IsScreenRecordingActive)
        {
            ScreenRecWaveformBars.Visibility = Visibility.Collapsed;
            ScreenRecDottedLine.Visibility = Visibility.Collapsed;
            ScreenRecPlayPauseButton.Visibility = Visibility.Visible;
            UpdateScreenRecPlayPauseIcon(_screenRecordingService.IsPaused);
        }
    }

    private void CompactScreenRecordingView_MouseLeave(object sender, MouseEventArgs e)
    {
        _isScreenRecHovered = false;
        if (IsScreenRecordingActive)
        {
            if (_screenRecordingService.IsPaused)
            {
                ScreenRecWaveformBars.Visibility = Visibility.Collapsed;
                ScreenRecDottedLine.Visibility = Visibility.Visible;
                ScreenRecPlayPauseButton.Visibility = Visibility.Visible;
            }
            else
            {
                ScreenRecWaveformBars.Visibility = Visibility.Visible;
                ScreenRecDottedLine.Visibility = Visibility.Collapsed;
                ScreenRecPlayPauseButton.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void ScreenRecPlayPauseButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _screenRecordingService.TogglePauseResume();
        UpdateScreenRecPlayPauseIcon(_screenRecordingService.IsPaused);
        UpdateScreenRecPulseDot(_screenRecordingService.IsPaused);
    }

    private void UpdateScreenRecPlayPauseIcon(bool isPaused)
    {
        if (ScreenRecPlayPauseIcon == null) return;
        if (isPaused)
        {
            // Play icon (triangle)
            ScreenRecPlayPauseIcon.Data = Geometry.Parse("M 8,5 L 19,12 L 8,19 L 8,5 Z");
            ScreenRecPlayPauseButton.ToolTip = "Resume Screen Recording";
        }
        else
        {
            // Pause icon (two vertical bars)
            ScreenRecPlayPauseIcon.Data = Geometry.Parse("M 6,19 L 10,19 L 10,5 L 6,5 L 6,19 Z M 14,5 L 14,19 L 18,19 L 18,5 L 14,5 Z");
            ScreenRecPlayPauseButton.ToolTip = "Pause Screen Recording";
        }
    }

    private void UpdateScreenRecPulseDot(bool isPaused)
    {
        if (ScreenRecPulseDot == null) return;
        if (isPaused)
        {
            ScreenRecPulseDot.BeginAnimation(UIElement.OpacityProperty, null);
            ScreenRecPulseDot.Opacity = 0.45;
        }
        else
        {
            var anim = new DoubleAnimation
            {
                From = 1.0,
                To = 0.35,
                Duration = TimeSpan.FromMilliseconds(700),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            ScreenRecPulseDot.BeginAnimation(UIElement.OpacityProperty, anim);
        }
    }

    private void StopScreenRecPulseDot()
    {
        if (ScreenRecPulseDot != null)
        {
            ScreenRecPulseDot.BeginAnimation(UIElement.OpacityProperty, null);
            ScreenRecPulseDot.Opacity = 1.0;
        }
    }

    private void CompactVoiceRecordingView_MouseEnter(object sender, MouseEventArgs e)
    {
        _isVoiceRecHovered = _settingsService.Current.AutoExpandOnHover;
        UpdateVoiceRecordingHoverPresentation();
    }

    private void CompactVoiceRecordingView_MouseLeave(object sender, MouseEventArgs e)
    {
        _isVoiceRecHovered = false;
        UpdateVoiceRecordingHoverPresentation();
    }

    private void UpdateVoiceRecordingHoverPresentation()
    {
        if (!IsVoiceRecordingActive) return;
        bool isPaused = _voiceRecordingService.IsPaused;
        UpdateVoiceRecPlayPauseIcon(isPaused);

        if (isPaused)
        {
            RecordingWaveformBars.Visibility = Visibility.Collapsed;
            VoiceRecDottedLine.Visibility = Visibility.Visible;
            VoiceRecCircleButton.Visibility = Visibility.Visible;
        }
        else
        {
            RecordingWaveformBars.Visibility = Visibility.Visible;
            VoiceRecDottedLine.Visibility = Visibility.Collapsed;
            VoiceRecCircleButton.Visibility = _isVoiceRecHovered ? Visibility.Visible : Visibility.Collapsed;
        }
        AnimateCompactActivityState();
    }

    private void VoiceRecCircleButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _voiceRecordingService.TogglePauseResume();
        UpdateVoiceRecordingHoverPresentation();
    }

    private void UpdateVoiceRecPlayPauseIcon(bool isPaused)
    {
        if (VoiceRecCircleButton == null) return;
        VoiceRecButtonInnerSquare.Visibility = Visibility.Visible;
        VoiceRecButtonPauseBars.Visibility = Visibility.Collapsed;
        VoiceRecCircleButton.ToolTip = isPaused ? "Resume Recording" : "Pause Recording";
        CompactRecordingDurationText.FontSize = (_isVoiceRecHovered || isPaused) ? 16.0 : 15.0;
    }

    private void ScreenRecordingStop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _screenRecordingService.StopActiveRecording();
    }

    private void OnClipboardTextChanged(string text)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableDragDropClipboard || IsFeedbackSurfaceActive || !CanAutoShowDock) return;
            _clipboardFeedbackTimer.Stop();
            _clipboardFeedbackTimer.Start();
            UpdateCompactViewVisibility();
        });
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        string timeStr = now.ToString("h:mm tt");
        string dateStr = now.ToString("ddd, MMM d");

        CompactTimeText.Text = timeStr;
        CompactDateText.Text = _weatherService?.CurrentWeather is { } weather
            ? $"{weather.Temperature:0}{weather.Unit}" : "--°";
        CompactClockView.ToolTip = _weatherService?.CurrentWeather is { } current
            ? $"{dateStr} · {current.CityName} · {current.ConditionText}" : dateStr;

        if (IdleClockTimeText != null)
        {
            IdleClockTimeText.Text = now.ToString("h:mm");
            IdleClockAmPmText.Text = now.ToString("tt");
            IdleClockDateText.Text = now.ToString("dddd, MMMM d");
        }
    }

    #region Idle Clock & Weather View

    private void OnWeatherUpdated(WeatherInfo info)
    {
        Dispatcher.Invoke(() =>
        {
            UpdateClock();
            UpdateWeatherUI(info);
        });
    }

    private void UpdateIdleClockAndWeatherUI()
    {
        UpdateClock();
        UpdateWeatherUI(_weatherService.CurrentWeather);
        if (WeatherLocationInput != null && string.IsNullOrWhiteSpace(WeatherLocationInput.Text))
        {
            WeatherLocationInput.Text = _weatherService.Settings.City;
        }
    }

    private void UpdateWeatherUI(WeatherInfo? info)
    {
        if (info == null)
        {
            if (IdleWeatherTempText != null) IdleWeatherTempText.Text = "--°";
            if (IdleWeatherConditionText != null) IdleWeatherConditionText.Text = "Loading...";
            if (IdleWeatherLocationText != null) IdleWeatherLocationText.Text = _weatherService.Settings.City;
            return;
        }

        if (IdleWeatherTempText != null) IdleWeatherTempText.Text = $"{info.Temperature:0}°";
        if (IdleWeatherConditionText != null) IdleWeatherConditionText.Text = info.ConditionText;
        if (IdleWeatherLocationText != null) IdleWeatherLocationText.Text = info.CityName;

        // Update weather icon path & colors
        if (IdleWeatherIconPath != null)
        {
            try
            {
                switch (info.WeatherIconKey)
                {
                    case "Sun":
                        IdleWeatherIconPath.Data = Geometry.Parse("M12,7 A5,5 0 1,0 12,17 A5,5 0 1,0 12,7 Z M12,1 L12,4 M12,20 L12,23 M1,12 L4,12 M20,12 L22,12 M4.22,4.22 L6.34,6.34 M17.66,17.66 L19.78,19.78 M4.22,19.78 L6.34,17.66 M17.66,6.34 L19.78,4.22");
                        IdleWeatherIconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD60A"));
                        IdleWeatherIconPath.Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD60A"));
                        IdleWeatherIconPath.StrokeThickness = 1.8;
                        break;
                    case "Moon":
                        IdleWeatherIconPath.Data = Geometry.Parse("M 12.3,10.2 C 7.5,10.2 3.6,6.3 3.6,1.5 C 3.6,1.0 3.7,0.5 3.8,0 C 1.5,1.2 0,3.6 0,6.4 C 0,10.5 3.3,13.8 7.4,13.8 C 10.2,13.8 12.6,12.3 13.8,10.0 C 13.3,10.1 12.8,10.2 12.3,10.2 Z");
                        IdleWeatherIconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#5E5CE6"));
                        IdleWeatherIconPath.Stroke = null;
                        break;
                    case "Rain":
                        IdleWeatherIconPath.Data = Geometry.Parse("M19.35,10.04 C18.67,6.59 15.64,4 12,4 C9.11,4 6.6,5.64 5.35,8.04 C2.34,8.36 0,10.91 0,14 C0,17.31 2.69,20 6,20 L19,20 C21.76,20 24,17.76 24,15 C24,12.36 21.95,10.22 19.35,10.04 Z M8,22 L6,25 M12,22 L10,25 M16,22 L14,25");
                        IdleWeatherIconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A84FF"));
                        IdleWeatherIconPath.Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0A84FF"));
                        IdleWeatherIconPath.StrokeThickness = 1.2;
                        break;
                    case "Snow":
                        IdleWeatherIconPath.Data = Geometry.Parse("M12,2 L12,22 M2,12 L22,12 M4.93,4.93 L19.07,19.07 M4.93,19.07 L19.07,4.93 M9,4 L12,7 L15,4 M9,20 L12,17 L15,20 M4,9 L7,12 L4,15 M20,9 L17,12 L20,15");
                        IdleWeatherIconPath.Fill = null;
                        IdleWeatherIconPath.Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64D2FF"));
                        IdleWeatherIconPath.StrokeThickness = 1.5;
                        break;
                    case "Thunderstorm":
                        IdleWeatherIconPath.Data = Geometry.Parse("M19.35,10.04 C18.67,6.59 15.64,4 12,4 C9.11,4 6.6,5.64 5.35,8.04 C2.34,8.36 0,10.91 0,14 C0,17.31 2.69,20 6,20 L13,20 L11,24 L16,24 L10,30 L12,25 L8,25 Z");
                        IdleWeatherIconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFD60A"));
                        IdleWeatherIconPath.Stroke = null;
                        break;
                    default:
                        // Cloudy or Partly Cloudy
                        IdleWeatherIconPath.Data = Geometry.Parse("M19.35,10.04 C18.67,6.59 15.64,4 12,4 C9.11,4 6.6,5.64 5.35,8.04 C2.34,8.36 0,10.91 0,14 C0,17.31 2.69,20 6,20 L19,20 C21.76,20 24,17.76 24,15 C24,12.36 21.95,10.22 19.35,10.04 Z");
                        IdleWeatherIconPath.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#64D2FF"));
                        IdleWeatherIconPath.Stroke = null;
                        break;
                }
            }
            catch { }
        }
    }

    private void IdleWeatherGearButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _autoCollapseTimer.Stop();

        // Enable window activation so physical keyboard routes directly to our TextBox
        WindowHelper.SetActivationEnabled(this, true);
        this.Activate();

        IdleWeatherMainPanel.Visibility = Visibility.Collapsed;
        IdleWeatherSettingsPanel.Visibility = Visibility.Visible;
        WeatherLocationInput.Text = _weatherService.Settings.City;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            WeatherLocationInput.Focus();
            Keyboard.Focus(WeatherLocationInput);
            WeatherLocationInput.SelectAll();
        });
    }

    private void WeatherLocationInput_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        WindowHelper.SetActivationEnabled(this, true);
        this.Activate();
        WeatherLocationInput.Focus();
    }

    private void WeatherSettingsBackButton_MouseDown(object sender, MouseButtonEventArgs? e)
    {
        if (e != null) e.Handled = true;
        WindowHelper.SetActivationEnabled(this, false);
        IdleWeatherSettingsPanel.Visibility = Visibility.Collapsed;
        IdleWeatherMainPanel.Visibility = Visibility.Visible;
    }

    private async void WeatherSaveButton_MouseDown(object sender, MouseButtonEventArgs? e)
    {
        if (e != null) e.Handled = true;
        string query = WeatherLocationInput.Text;
        if (!string.IsNullOrWhiteSpace(query))
        {
            if (!await _weatherService.SetLocationAsync(query)) return;
            SaveNotchWeatherSettings(autoDetect: false);
        }
        WindowHelper.SetActivationEnabled(this, false);
        IdleWeatherSettingsPanel.Visibility = Visibility.Collapsed;
        IdleWeatherMainPanel.Visibility = Visibility.Visible;
    }

    private void WeatherLocationInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            WeatherSaveButton_MouseDown(sender, null);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            WeatherSettingsBackButton_MouseDown(sender, null);
        }
    }

    private async void WeatherAutoDetectButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!await _weatherService.AutoDetectLocationAsync()) return;
        SaveNotchWeatherSettings(autoDetect: true);
        WeatherLocationInput.Text = _weatherService.Settings.City;
        WindowHelper.SetActivationEnabled(this, false);
        IdleWeatherSettingsPanel.Visibility = Visibility.Collapsed;
        IdleWeatherMainPanel.Visibility = Visibility.Visible;
    }

    private async void WeatherTempToggle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        await _weatherService.ToggleUnitAsync();
        SaveNotchWeatherSettings(autoDetect: string.IsNullOrWhiteSpace(SharedSettingsStore.Load().WeatherCity));
    }

    private void SaveNotchWeatherSettings(bool autoDetect)
    {
        var settings = SharedSettingsStore.Load();
        settings.WeatherCity = autoDetect ? string.Empty : _weatherService.Settings.City;
        settings.WeatherUseCelsius = _weatherService.Settings.UseCelsius;
        SharedSettingsStore.Save(settings);
    }

    #endregion

    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        await _mediaManager.TogglePlayPauseAsync();
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        await _mediaManager.PreviousAsync();
    }

    private async void NextButton_Click(object sender, RoutedEventArgs e)
    {
        await _mediaManager.NextAsync();
    }

    private void CollapseButton_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = false;
        CollapseDock();
    }

    private void StyleToggleButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = SharedSettingsStore.Load();
        settings.IsNotchAttachedMode = !_isNotchMode;
        SharedSettingsStore.Save(settings);
        _isNotchMode = !_isNotchMode;
        IslandNotch.IsNotchMode = _isNotchMode;
        IslandShadow.IsNotchMode = _isNotchMode;

        if (_isNotchMode)
        {
            Top = 0;
            IslandContainer.Margin = new Thickness(0, 0, 0, 0);
        }
        else
        {
            Top = 8;
            IslandContainer.Margin = new Thickness(0, 0, 0, 0);
        }
    }

    private void HardwareBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IsLoaded)
        {
            int val = (int)e.NewValue;
            HardwareBrightnessText.Text = $"{val}%";
            BrightnessManager.SetBrightness(val);
        }
    }

    private void SnapLeft_Click(object sender, RoutedEventArgs e)
    {
        WindowSnappingService.SnapForegroundWindow(SnapPosition.LeftHalf);
    }

    private void SnapRight_Click(object sender, RoutedEventArgs e)
    {
        WindowSnappingService.SnapForegroundWindow(SnapPosition.RightHalf);
    }

    private void SnapTop_Click(object sender, RoutedEventArgs e)
    {
        WindowSnappingService.SnapForegroundWindow(SnapPosition.TopHalf);
    }

    private void SnapMax_Click(object sender, RoutedEventArgs e)
    {
        WindowSnappingService.SnapForegroundWindow(SnapPosition.Maximize);
    }

    private void StartFocusTimerPreset_Click(object sender, RoutedEventArgs e)
    {
        _focusService.Start(25);
        CollapseDock();
        UpdateCompactViewVisibility();
    }

    private void DismissNotifButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_currentNotification != null)
        {
            _notificationService.Dismiss(_currentNotification.Id);
        }
    }

    private void CompactNotificationView_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _activeCategory = IslandCategory.AppNotification;
        _isNotificationAlertActive = true;
        if (_currentNotification != null)
        {
            UpdateNotificationUI(_currentNotification);
        }
        ExpandDock();

        // After clicking, if no reply or action within 5s, dismiss and collapse
        _notificationAlertTimer.Stop();
        _notificationAlertTimer.Interval = TimeSpan.FromSeconds(5.0);
        _notificationAlertTimer.Start();
    }

    private void SyncClockAlarm()
    {
        var active = _notificationService.ActiveNotifications.LastOrDefault(n => n.ClockAlarmTitle != null);
        if (_settingsService.Current.EnableTimersAndAlarms && active?.ClockAlarmTitle is { } title)
        {
            if (_alarmService.ActiveNotificationId != active.Id)
            {
                _alarmService.TriggerAlarm(title, active.Id);
            }
        }
        else if (_alarmService.ActiveNotificationId is uint id &&
                 !_notificationService.ActiveNotifications.Any(n => n.Id == id))
        {
            _alarmService.Dismiss();
        }
    }

    private void OnNotificationReceived(IslandNotification notif)
    {
        if (notif.ClockAlarmTitle != null) return;

        if (!_settingsService.Current.EnableNotifications)
        {
            return;
        }

        // Apple Dynamic Island Incoming Call Banner
        if (notif.IsIncomingCall)
        {
            Dispatcher.Invoke(() =>
            {
                ShowIncomingCall(notif);
            });
            return;
        }

        // Don't hijack with notifications from media apps when media track updates (handled natively by media controls)
        if (notif.AppType == KnownNotificationApp.Spotify ||
            notif.AppType == KnownNotificationApp.AppleMusic ||
            notif.AppName.Contains("Apple Music", StringComparison.OrdinalIgnoreCase) ||
            notif.AppName.Contains("Spotify", StringComparison.OrdinalIgnoreCase) ||
            notif.AppName.Contains("Windows Media Player", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Fix mismatch/clash: Filter out Windows system power & energy saver toast notifications
        // because PowerModeWatcherService handles power mode transitions in its dedicated compact pill
        if (notif.AppName.Contains("Power & Battery", StringComparison.OrdinalIgnoreCase) ||
            notif.AppName.Contains("Energy saver", StringComparison.OrdinalIgnoreCase) ||
            notif.Title.Contains("Energy saver", StringComparison.OrdinalIgnoreCase) ||
            notif.Title.Contains("Battery saver", StringComparison.OrdinalIgnoreCase) ||
            notif.Message.Contains("Energy saver is on", StringComparison.OrdinalIgnoreCase) ||
            notif.Message.Contains("Energy saver is off", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        App.Log($"Processing notification in MainWindow: App={notif.AppName}, Title={notif.Title}, Message={notif.Message}");

        Dispatcher.Invoke(() =>
        {
            _currentNotification = notif;
            _isNotificationAlertActive = true;
            _autoCollapseTimer.Stop();
            _bluetoothHoverCollapseTimer.Stop();
            _expandedByHover = false;
            UpdateNotificationUI(notif);
            _activeCategory = IslandCategory.AppNotification;

            ShowDockSmooth();
            WindowHelper.EnsureTopMost(this);

            // Clear any active unlock alert
            if (_isUnlockAlertActive)
            {
                _isUnlockAlertActive = false;
                _unlockAlertTimer.Stop();
                CompactUnlockView.Visibility = Visibility.Collapsed;
            }

            // Expand to show notification banner
            if (_isExpanded)
            {
                ShowActiveCategoryView();
            }
            else
            {
                ExpandDock();
            }

            _notificationAlertTimer.Stop();
            _notificationAlertTimer.Interval = TimeSpan.FromSeconds(5.0);
            _notificationAlertTimer.Start();
        });
    }

    private void OnNotificationsChanged()
    {
        Dispatcher.Invoke(() =>
        {
            SyncClockAlarm();
            if (!_settingsService.Current.EnableNotifications) return;
            if (!_isNotificationAlertActive)
            {
                _currentNotification = null;
            }
            else
            {
                _currentNotification = _notificationService.ActiveNotifications.LastOrDefault(n => n.ClockAlarmTitle == null);
                if (_currentNotification != null)
                {
                    UpdateNotificationUI(_currentNotification);
                }
            }

            if (!_notificationService.HasNotifications || !_isNotificationAlertActive)
            {
                _isNotificationAlertActive = false;
                _notificationAlertTimer.Stop();

                if (_isExpanded && _activeCategory == IslandCategory.AppNotification)
                {
                    CollapseDock();
                }
            }

            UpdateCompactViewVisibility();
            if (_isExpanded && _activeCategory == IslandCategory.MultiOperations)
            {
                UpdateMultiOperationsUI();
                AnimateIsland(ExpandedWidth, GetMultiOperationsHeight());
            }
        });
    }

    private void UpdateCompactViewVisibility()
    {
        if (!IsAnyTimerActive && _isTimerHovered)
        {
            _isTimerHovered = false;
            CompactTimerBackgroundIcon.Visibility = Visibility.Visible;
            CompactTimerControlsPanel.Visibility = Visibility.Collapsed;
            CompactTimerLabel.Visibility = Visibility.Collapsed;
        }
        if (!IsVoiceRecordingActive && _isVoiceRecHovered)
        {
            _isVoiceRecHovered = false;
            VoiceRecCircleButton.Visibility = Visibility.Collapsed;
            VoiceRecordingWaveformScale.ScaleX = 1.0;
            VoiceRecordingWaveformScale.ScaleY = 1.0;
            CompactRecordingDurationText.FontSize = 16.5;
        }
        if (!_isAlarmActive && _isAlarmHovered)
        {
            _isAlarmHovered = false;
            CompactAlarmTitleText.Visibility = Visibility.Collapsed;
            AlarmSnoozeButton.Visibility = Visibility.Collapsed;
        }

        CompactView.Height = CurrentCompactHeight;

        if (_isExpanded)
        {
            SetWifiActivityAnimation(false);
            CompactView.Visibility = Visibility.Collapsed;
            DetachedBubbleContainer.Visibility = Visibility.Collapsed;
            DetachedLeftContainer.Visibility = Visibility.Collapsed;
            return;
        }

        if (_isDragActive || _isDropFeedbackActive || _dragDropFeedbackTimer.IsEnabled)
        {
            SetWifiActivityAnimation(false);
            CompactView.Visibility = Visibility.Collapsed;
            ExpandedContainer.Visibility = Visibility.Collapsed;
            DetachedBubbleContainer.Visibility = Visibility.Collapsed;
            DetachedLeftContainer.Visibility = Visibility.Collapsed;
            return;
        }

        // Recover from stale expanded/animation visibility state. A background
        // activity should always have a visible compact presentation when collapsed.
        CompactView.Visibility = Visibility.Visible;
        ExpandedContainer.BeginAnimation(OpacityProperty, null);
        ExpandedContainer.Opacity = 0.0;
        ExpandedContainer.Visibility = Visibility.Collapsed;
        if (HasActiveContent &&
            CanAutoShowDock &&
            (IslandContainer.Visibility != Visibility.Visible || IslandContainer.Opacity < 0.99))
        {
            ShowDockSmooth();
        }

        bool showRecordingDotWithMedia = ShowRecordingDotWithMedia;
        MediaPrivacyPanel.Visibility = _isPrivacyIndicatorActive || showRecordingDotWithMedia
            ? Visibility.Visible
            : Visibility.Collapsed;
        MediaCameraDot.Visibility = _isCameraActive ? Visibility.Visible : Visibility.Collapsed;
        MediaMicDot.Visibility = _isMicrophoneActive ? Visibility.Visible : Visibility.Collapsed;
        if (showRecordingDotWithMedia)
        {
            CompactRecordingActivityDot.Visibility = Visibility.Visible;
            if (!CompactRecordingActivityDot.HasAnimatedProperties)
            {
                CompactRecordingActivityDot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.15,
                    TimeSpan.FromMilliseconds(ActivityIndicatorBlinkIntervalMs / 2.0))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
            }
        }
        else
        {
            CompactRecordingActivityDot.BeginAnimation(OpacityProperty, null);
            CompactRecordingActivityDot.Opacity = 1.0;
            CompactRecordingActivityDot.Visibility = Visibility.Collapsed;
        }

        if (!IsSplitActive || HasActiveAlert)
        {
            DetachedBubbleContainer.Visibility = Visibility.Collapsed;
            DetachedLeftContainer.Visibility = Visibility.Collapsed;
        }

        // Apply the next view directly. Taking a still-active timer out of the
        // visual tree during a background refresh drops hover and mouse capture.
        FrameworkElement? nextView = true switch
        {
            _ when _isIncomingCallActive => CompactIncomingCallView,
            _ when IsAlarmActive => CompactAlarmView,
            _ when _isUnlockAlertActive => CompactUnlockView,
            _ when _isSilentRingAlertActive => CompactSilentRingView,
            _ when _isChargingAlertActive => CompactChargingView,
            _ when _isPowerModeAlertActive => CompactPowerModeView,
            _ when _isDndAlertActive => CompactDndView,
            _ when _isNightModeAlertActive => CompactNightModeView,
            _ when _isBluetoothAlertActive => CompactBluetoothView,
            _ when _isWifiAlertActive && IsWifiActivityActive => CompactWifiView,
            _ when _isNotificationAlertActive && _currentNotification != null => CompactNotificationView,
            _ when IsSplitActive => SplitLeadingMediaView,
            _ when IsAnyTimerActive => CompactLiveTimerView,
            _ when IsScreenRecordingActive => CompactScreenRecordingView,
            _ when IsVoiceRecordingActive => CompactVoiceRecordingView,
            _ when IsMusicActive => CompactMediaView,
            _ when _clipboardFeedbackTimer.IsEnabled => CompactClipboardFeedback,
            _ when _shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard => CompactShelfView,
            _ => null
        };

        if (nextView == CompactShelfView)
        {
            CompactShelfCountText.Text = _shelfItems.Count == 1 ? "1 held" : $"{_shelfItems.Count} held";
        }

        foreach (UIElement view in CompactView.Children)
        {
            Visibility visibility = view == nextView ? Visibility.Visible : Visibility.Collapsed;
            if (view.Visibility != visibility) view.Visibility = visibility;
        }

        SetWifiActivityAnimation(_isWifiAlertActive && IsWifiActivityActive);
        UpdateNightModePillVisibility();
        UpdatePrivacyIndicatorsUI(_isCameraActive, _isMicrophoneActive);

        if (!_isExpanded)
        {
            if (!_isExpanded)
            {
                AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
            }
        }
    }

    private void UpdateNotificationUI(IslandNotification notif)
    {
        NotificationTitleText.Text = notif.DisplayTitle;
        NotificationSubtext.Text = string.IsNullOrWhiteSpace(notif.Message) ? "Notification" : notif.Message;
        NotificationTimeText.Text = "now";
        CompactNotifCountText.Text = Math.Max(1, _notificationService.Count).ToString();

        CompactNotifIcon.SetNotification(notif);
        ExpandedNotifIcon.SetNotification(notif);
        NotificationContentScroller.ScrollToTop();
        if (_isExpanded && _activeCategory == IslandCategory.AppNotification)
            ResizeExpandedDock();
    }

    #region Incoming Call Notifications (Apple Dynamic Island)

    public void ShowIncomingCall(IslandNotification notif)
    {
        if (!_settingsService.Current.EnableNotifications) return;
        _autoCollapseTimer.Stop();
        _bluetoothHoverCollapseTimer.Stop();
        _expandedByHover = false;
        _currentIncomingCall = notif;
        _isIncomingCallActive = true;

        ClearTemporaryAlerts();

        // Update Compact incoming call UI
        CompactIncomingCallerText.Text = string.IsNullOrWhiteSpace(notif.Title) ? notif.AppName : notif.Title;

        // Update Expanded incoming call UI
        IncomingCallerNameText.Text = string.IsNullOrWhiteSpace(notif.Title) ? notif.AppName : notif.Title;
        IncomingCallAppNameText.Text = $"{notif.AppName} Audio Call";

        if (notif.AppLogo != null)
        {
            IncomingCallerAvatarImage.Source = notif.AppLogo;
            IncomingCallerAvatarImage.Visibility = Visibility.Visible;
            IncomingCallerAvatarBorder.Visibility = Visibility.Visible;
            IncomingCallAppIcon.Visibility = Visibility.Collapsed;
        }
        else
        {
            IncomingCallerAvatarImage.Source = null;
            IncomingCallerAvatarImage.Visibility = Visibility.Collapsed;
            IncomingCallerAvatarBorder.Visibility = Visibility.Collapsed;
            IncomingCallAppIcon.Visibility = Visibility.Visible;
            IncomingCallAppIcon.SetNotification(notif);
        }

        // Ringing animation on compact phone icon
        var ringAnim = new DoubleAnimation(1.0, 0.25, TimeSpan.FromMilliseconds(450))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        CompactIncomingPhoneIcon.BeginAnimation(OpacityProperty, ringAnim);

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);

        // Auto-expand into Apple Dynamic Island Incoming Call Card
        _activeCategory = IslandCategory.IncomingCall;
        if (_isExpanded)
        {
            ShowActiveCategoryView();
        }
        else
        {
            ExpandDock();
        }

        // Standard 30s ringing timeout
        _incomingCallAlertTimer.Stop();
        _incomingCallAlertTimer.Interval = TimeSpan.FromSeconds(30.0);
        _incomingCallAlertTimer.Start();
    }

    private void DeclineCall_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        DismissIncomingCall(userAction: true);
    }

    private void AcceptCall_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _incomingCallAlertTimer.Stop();
        CompactIncomingPhoneIcon.BeginAnimation(OpacityProperty, null);
        CompactIncomingPhoneIcon.Opacity = 1.0;

        uint? notifId = _currentIncomingCall?.Id;
        string callerName = _currentIncomingCall?.Title ?? "Call";
        string appName = _currentIncomingCall?.AppName ?? "Phone";

        _isIncomingCallActive = false;
        _currentIncomingCall = null;

        if (notifId.HasValue)
        {
            _notificationService.Dismiss(notifId.Value);
        }

        // Transition smoothly to active call state:
        // Set voice recording service simulated call state or show ongoing call pill
        _voiceRecordingService.SimulateCall(callerName, appName);

        if (_isExpanded)
        {
            CollapseDock();
        }
        else
        {
            UpdateCompactViewVisibility();
        }
    }

    public void DismissIncomingCall(bool userAction = false)
    {
        _incomingCallAlertTimer.Stop();
        CompactIncomingPhoneIcon.BeginAnimation(OpacityProperty, null);
        CompactIncomingPhoneIcon.Opacity = 1.0;

        if (_currentIncomingCall != null)
        {
            _notificationService.Dismiss(_currentIncomingCall.Id);
            _currentIncomingCall = null;
        }

        _isIncomingCallActive = false;

        if (_isExpanded && _activeCategory == IslandCategory.IncomingCall)
        {
            CollapseDock();
        }
        else
        {
            UpdateCompactViewVisibility();
        }
    }

    private void SimulateTestIncomingCall()
    {
        var testNotif = new IslandNotification
        {
            Id = 999999,
            AppName = "WhatsApp",
            Title = "Aryan Das",
            Message = "Incoming voice call...",
            ReceivedTime = DateTime.Now
        };
        ShowIncomingCall(testNotif);
    }

    #endregion

    private void Start15MinTimer_Click(object sender, RoutedEventArgs e)
    {
        _focusService.Start(5);
        CollapseDock();
        UpdateCompactViewVisibility();
    }

    private void DetachedLeftContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoCollapseTimer.Stop();
    }

    private void DetachedLeftContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        ScheduleHoverCollapse();
    }

    private void DetachedLeftContainer_MouseDown(object sender, MouseButtonEventArgs e)
    {
    }

    private void DetachedBubbleContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoCollapseTimer.Stop();
        // User explicit requirement: timer stays in notch / bubble without expanding
    }

    private void DetachedBubbleContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        ScheduleHoverCollapse();
    }

    private void DetachedBubbleContainer_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // User explicit requirement: timer stays in notch / bubble without expanding
    }

    private void DetachedSecondaryContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _autoCollapseTimer.Stop();
    }

    private void DetachedSecondaryContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        ScheduleHoverCollapse();
    }

    private void DetachedSecondaryContainer_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // User explicit requirement: secondary satellite remains docked / compact
    }

    #region Live Lyrics / Captions

    private void OnLyricsAvailabilityChanged(bool hasLyrics)
    {
        Dispatcher.Invoke(() =>
        {
            ExpandedLyricsButton.Visibility = hasLyrics ? Visibility.Visible : Visibility.Collapsed;
            if (!hasLyrics && _activeCategory == IslandCategory.LiveLyrics)
            {
                if (IslandContainer.IsMouseOver)
                {
                    _activeCategory = IslandCategory.MediaPlayback;
                    ShowActiveCategoryView();
                    AnimateIsland(ExpandedWidth, ExpandedHeight);
                }
                else
                {
                    CollapseDock();
                }
                UpdateLyricsIconState();
            }
        });
    }

    private void UpdateLyricsIconState()
    {
        bool isLyrics = _activeCategory == IslandCategory.LiveLyrics;
        if (ExpandedLyricsIconPath != null)
        {
            ExpandedLyricsIconPath.Fill = isLyrics
                ? (Brush)FindResource("AccentColorBrush")
                : (Brush)FindResource("TextSecondaryBrush");
        }
    }

    private bool _isLyricsLayerAActive = true;

    private void ToggleLiveLyrics()
    {
        if (!IsMusicActive || !_lyricsService.HasLyrics) return;

        if (_activeCategory == IslandCategory.LiveLyrics)
        {
            // Toggle back to media player if mouse is over, or collapse
            if (IslandContainer.IsMouseOver)
            {
                _activeCategory = IslandCategory.MediaPlayback;
                ShowActiveCategoryView();
                AnimateIsland(ExpandedWidth, ExpandedHeight);
            }
            else
            {
                CollapseDock();
            }
            UpdateLyricsIconState();
        }
        else
        {
            _activeCategory = IslandCategory.LiveLyrics;
            _isExpanded = true;
            _autoCollapseTimer.Stop();

            _lyricsService.StartTracking();

            CompactView.BeginAnimation(OpacityProperty, null);
            CompactView.Opacity = 0.0;
            CompactView.Visibility = Visibility.Collapsed;

            ExpandedContainer.Visibility = Visibility.Visible;
            ShowActiveCategoryView();
            var fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(150));
            ExpandedContainer.BeginAnimation(OpacityProperty, fadeIn);

            AnimateIsland(ExpandedLyricsWidth, ExpandedLyricsHeight);
            UpdateLyricsIconState();

            // Reset layer transforms and force immediate line render
            _isLyricsLayerAActive = true;
            LyricsLayerA.BeginAnimation(OpacityProperty, null);
            LyricsLayerB.BeginAnimation(OpacityProperty, null);
            LyricsTransA.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsTransB.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsLayerA.Visibility = Visibility.Visible;
            LyricsLayerA.Opacity = 1.0;
            LyricsTransA.Y = 0;
            LyricsLayerB.Visibility = Visibility.Collapsed;
            LyricsLayerB.Opacity = 0.0;
            LyricsTransB.Y = 0;

            _lyricsService.ForceRefresh();
        }
    }

    private void OnLyricsActiveLineChanged(string prev, string curr, string next, string nextPlusOne, int newIdx, int oldIdx)
    {
        Dispatcher.Invoke(() =>
        {
            string cleanCurr = string.IsNullOrWhiteSpace(curr) ? "♪ Music ♪" : curr;

            if (_activeCategory != IslandCategory.LiveLyrics || ViewLiveLyrics.Visibility != Visibility.Visible || oldIdx == -2)
            {
                // Immediate update without animation
                var actPrev = _isLyricsLayerAActive ? LyricsA_Prev : LyricsB_Prev;
                var actCurr = _isLyricsLayerAActive ? LyricsA_Curr : LyricsB_Curr;
                var actNext = _isLyricsLayerAActive ? LyricsA_Next : LyricsB_Next;
                if (actPrev != null) actPrev.Text = prev;
                if (actCurr != null) actCurr.Text = cleanCurr;
                if (actNext != null) actNext.Text = next;
                return;
            }

            var incomingLayer = _isLyricsLayerAActive ? LyricsLayerB : LyricsLayerA;
            var outgoingLayer = _isLyricsLayerAActive ? LyricsLayerA : LyricsLayerB;
            var incomingTrans = _isLyricsLayerAActive ? LyricsTransB : LyricsTransA;
            var outgoingTrans = _isLyricsLayerAActive ? LyricsTransA : LyricsTransB;
            var incomingScale = _isLyricsLayerAActive ? LyricsB_Scale : LyricsA_Scale;

            var inPrev = _isLyricsLayerAActive ? LyricsB_Prev : LyricsA_Prev;
            var inCurr = _isLyricsLayerAActive ? LyricsB_Curr : LyricsA_Curr;
            var inNext = _isLyricsLayerAActive ? LyricsB_Next : LyricsA_Next;

            if (inPrev != null) inPrev.Text = prev;
            if (inCurr != null) inCurr.Text = cleanCurr;
            if (inNext != null) inNext.Text = next;

            incomingLayer.Visibility = Visibility.Visible;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(260);

            if (newIdx == oldIdx + 1)
            {
                // Natural forward roll: lines glide smoothly UPWARDS
                var outSlide = new DoubleAnimation(0.0, -18.0, dur) { EasingFunction = ease };
                var outFade = new DoubleAnimation(1.0, 0.0, dur) { EasingFunction = ease };

                var inSlide = new DoubleAnimation(18.0, 0.0, dur) { EasingFunction = ease };
                var inFade = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };
                var inScaleAnim = new DoubleAnimation(0.95, 1.0, dur) { EasingFunction = ease };

                outgoingTrans.BeginAnimation(TranslateTransform.YProperty, outSlide);
                outgoingLayer.BeginAnimation(OpacityProperty, outFade);

                incomingTrans.BeginAnimation(TranslateTransform.YProperty, inSlide);
                incomingLayer.BeginAnimation(OpacityProperty, inFade);
                incomingScale?.BeginAnimation(ScaleTransform.ScaleXProperty, inScaleAnim);
                incomingScale?.BeginAnimation(ScaleTransform.ScaleYProperty, inScaleAnim);
            }
            else if (newIdx == oldIdx - 1)
            {
                // Backward roll: lines glide smoothly DOWNWARDS
                var outSlide = new DoubleAnimation(0.0, 18.0, dur) { EasingFunction = ease };
                var outFade = new DoubleAnimation(1.0, 0.0, dur) { EasingFunction = ease };

                var inSlide = new DoubleAnimation(-18.0, 0.0, dur) { EasingFunction = ease };
                var inFade = new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = ease };

                outgoingTrans.BeginAnimation(TranslateTransform.YProperty, outSlide);
                outgoingLayer.BeginAnimation(OpacityProperty, outFade);

                incomingTrans.BeginAnimation(TranslateTransform.YProperty, inSlide);
                incomingLayer.BeginAnimation(OpacityProperty, inFade);
            }
            else
            {
                // Seek or skip: gentle cross-fade
                var crossDur = TimeSpan.FromMilliseconds(160);
                var outFade = new DoubleAnimation(1.0, 0.0, crossDur) { EasingFunction = ease };
                var inFade = new DoubleAnimation(0.0, 1.0, crossDur) { EasingFunction = ease };

                outgoingTrans.BeginAnimation(TranslateTransform.YProperty, null);
                outgoingTrans.Y = 0;
                incomingTrans.BeginAnimation(TranslateTransform.YProperty, null);
                incomingTrans.Y = 0;

                outgoingLayer.BeginAnimation(OpacityProperty, outFade);
                incomingLayer.BeginAnimation(OpacityProperty, inFade);
            }

            _isLyricsLayerAActive = !_isLyricsLayerAActive;
        });
    }

    private void ExpandedLyricsButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleLiveLyrics();
    }

    private void ViewLiveLyrics_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            e.Handled = true;
            ToggleLiveLyrics();
        }
    }

    #endregion

    private void OnPrivacyStateChanged(bool isCameraInUse, bool isMicInUse)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnablePrivacyDots)
            {
                UpdatePrivacyIndicatorsUI(false, false);
                return;
            }

            UpdatePrivacyIndicatorsUI(isCameraInUse, isMicInUse);

            if ((isCameraInUse || isMicInUse) && CanAutoShowDock)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);
            }
        });
    }

    private void UpdatePrivacyIndicatorsUI(bool isCameraInUse, bool isMicInUse)
    {
        bool anyActive = isCameraInUse || isMicInUse;
        _isPrivacyIndicatorActive = anyActive;
        _isCameraActive = isCameraInUse;
        _isMicrophoneActive = isMicInUse;

        Visibility camVis = isCameraInUse ? Visibility.Visible : Visibility.Collapsed;
        Visibility micVis = isMicInUse ? Visibility.Visible : Visibility.Collapsed;
        Visibility anyVis = anyActive ? Visibility.Visible : Visibility.Collapsed;

        // 1. Media View: Equalizer shifts to the left, privacy dots sit on the right
        MediaPrivacyPanel.Visibility = anyActive || ShowRecordingDotWithMedia
            ? Visibility.Visible
            : Visibility.Collapsed;
        MediaCameraDot.Visibility = camVis;
        MediaMicDot.Visibility = micVis;

        // 2. Split Leading Media View
        SplitPrivacyPanel.Visibility = anyVis;
        SplitCameraDot.Visibility = camVis;
        SplitMicDot.Visibility = micVis;

        // 3. Voice Recording View
        VoicePrivacyPanel.Visibility = anyVis;
        VoiceCameraDot.Visibility = camVis;
        VoiceMicDot.Visibility = micVis;

        // 4. Screen Recording View
        ScreenRecPrivacyPanel.Visibility = anyVis;
        ScreenRecCameraDot.Visibility = camVis;
        ScreenRecMicDot.Visibility = micVis;

        // 5. Live Timer View
        TimerPrivacyPanel.Visibility = anyVis;
        TimerCameraDot.Visibility = camVis;
        TimerMicDot.Visibility = micVis;

        // 6. Clock View
        ClockPrivacyPanel.Visibility = anyVis;
        ClockCameraDot.Visibility = camVis;
        ClockMicDot.Visibility = micVis;

        // 7. Standalone Notch Privacy Panel (for idle/blank notch when no specific view is showing)
        bool isBlankNotch = !IsMusicActive && !IsVoiceRecordingActive && !IsScreenRecordingActive && !IsAnyTimerActive &&
                            !_isAlarmActive && !_isBluetoothAlertActive && !_isPowerModeAlertActive &&
                            !_isChargingAlertActive && !_isNotificationAlertActive && !_isIncomingCallActive && !_isUnlockAlertActive &&
                            !_isSilentRingAlertActive && !_isDndAlertActive && !_isNightModeAlertActive && !_isWifiAlertActive &&
                            CompactClockView.Visibility != Visibility.Visible &&
                            CompactShelfView.Visibility != Visibility.Visible &&
                            CompactClipboardFeedback.Visibility != Visibility.Visible;

        CameraPrivacyDot.Visibility = camVis;
        MicPrivacyDot.Visibility = micVis;

        if (anyActive && isBlankNotch)
        {
            bool wasCollapsed = PrivacyIndicatorPanel.Visibility != Visibility.Visible;
            PrivacyIndicatorPanel.Visibility = Visibility.Visible;
            if (wasCollapsed)
            {
                var anim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop };
                PrivacyIndicatorPanel.Opacity = 1.0;
                PrivacyIndicatorPanel.BeginAnimation(OpacityProperty, anim);
            }
            else
            {
                PrivacyIndicatorPanel.BeginAnimation(OpacityProperty, null);
                PrivacyIndicatorPanel.Opacity = 1.0;
            }
        }
        else
        {
            PrivacyIndicatorPanel.BeginAnimation(OpacityProperty, null);
            PrivacyIndicatorPanel.Opacity = 0.0;
            PrivacyIndicatorPanel.Visibility = Visibility.Collapsed;
        }

        // Animate dock width to smoothly expand/contract
        if (!_isExpanded)
        {
            if (!_isExpanded)
            {
                AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
            }
        }
    }

    private void MediaPrivacyPanel_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _privacyService.CycleSimulation();
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            if (e.Key == Key.C)
            {
                _privacyService.ToggleCameraSimulation();
                e.Handled = true;
            }
            else if (e.Key == Key.M)
            {
                _privacyService.ToggleMicrophoneSimulation();
                e.Handled = true;
            }
            else if (e.Key == Key.S)
            {
                _screenRecordingService.ToggleManualTest();
                e.Handled = true;
            }
            else if (e.Key == Key.V)
            {
                _voiceRecordingService.SimulateToggle();
                e.Handled = true;
            }
            else if (e.Key == Key.Space)
            {
                if (IsScreenRecordingActive)
                {
                    _screenRecordingService.TogglePauseResume();
                    UpdateScreenRecPlayPauseIcon(_screenRecordingService.IsPaused);
                    UpdateScreenRecPulseDot(_screenRecordingService.IsPaused);
                    e.Handled = true;
                }
                else if (IsVoiceRecordingActive)
                {
                    _voiceRecordingService.TogglePauseResume();
                    UpdateVoiceRecPlayPauseIcon(_voiceRecordingService.IsPaused);
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.I)
            {
                // Test incoming call simulation
                SimulateTestIncomingCall();
                e.Handled = true;
            }
            else if (e.Key == Key.W)
            {
                // Test Wi-Fi connected alert (5s auto-dismiss)
                TriggerWifiConnectedAlert(_lastWifiNetworkName ?? "Jio_5", false);
                e.Handled = true;
            }
            else if (e.Key == Key.D)
            {
                // Test DND alert
                ShowDndAnimation(FocusAssistState.PriorityOnly);
                e.Handled = true;
            }
            else if (e.Key == Key.R)
            {
                // Test Silent / Ring toggle
                _lastMuteState = !_lastMuteState;
                ShowSilentRingAnimation(_lastMuteState);
                e.Handled = true;
            }
            else if (e.Key == Key.P)
            {
                // Test Power Mode cycle
                CycleTestPowerMode();
                e.Handled = true;
            }
            else if (e.Key == Key.T)
            {
                // Test Timer (5m)
                if (_focusService.IsRunning)
                {
                    _focusService.Stop();
                }
                else
                {
                    _focusService.Start(5);
                    ShowDockSmooth();
                    WindowHelper.EnsureTopMost(this);
                }
                e.Handled = true;
            }
            else if (e.Key == Key.N)
            {
                // Test Night Mode toggle
                _nightLightService.SimulateToggle();
                e.Handled = true;
            }
            else if (e.Key == Key.B)
            {
                // Test Bluetooth connection
                _bluetoothService.SimulateConnection("AirPods Pro", 85);
                e.Handled = true;
            }
            else if (e.Key == Key.A)
            {
                // Test Battery / Charging alert
                ShowBatteryAlert(BatteryAlertType.Charging);
                e.Handled = true;
            }
        }
    }

    #region Open Clipboard Drag-and-Drop Interaction

    private const double DragHoverWidth = 440.0;
    private const double DragHoverHeight = 112.0;

    private sealed class ShelfItem
    {
        public string DisplayName { get; init; } = "";
        public string ToolTipText { get; init; } = "";
        public string? FilePath { get; init; }
        public string? TextContent { get; init; }
        public System.Windows.Media.Imaging.BitmapSource? ImageContent { get; init; }
        public System.Windows.Media.ImageSource? Thumbnail { get; init; }
    }

    private readonly System.Collections.ObjectModel.ObservableCollection<ShelfItem> _shelfItems = new();
    private bool _isDraggingOutOfShelf;
    private Point _shelfDragStartPoint;
    private ShelfItem? _shelfDragCandidate;

    private void IslandContainer_PreviewDragEnter(object sender, DragEventArgs e)
    {
        if (!_settingsService.Current.EnableDragDropClipboard || _isDraggingOutOfShelf)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        App.Log($"DragEnter: DataFormats={string.Join(", ", e.Data.GetFormats())}");
        e.Handled = true;
        _isDragActive = true;
        _isDropFeedbackActive = false;
        _dragDropFeedbackTimer.Stop();
        _isExpanded = false;
        CompactView.BeginAnimation(OpacityProperty, null);
        ExpandedContainer.BeginAnimation(OpacityProperty, null);
        CompactView.Visibility = Visibility.Collapsed;
        ExpandedContainer.Visibility = Visibility.Collapsed;
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;
        AnimateIslandDimension(WidthProperty, DragHoverWidth);
        AnimateIslandDimension(HeightProperty, DragHoverHeight);

        DragDropFeedbackOverlay.Visibility = Visibility.Visible;
        DragDropFeedbackOverlay.Opacity = 1.0;
        DragShelfIndicator.Visibility = Visibility.Visible;
        DragCopiedSuccessIndicator.Visibility = Visibility.Collapsed;
        DragShareSuccessIndicator.Visibility = Visibility.Collapsed;

        UpdateDragHoverIndicators(e.GetPosition(IslandContainer));
        e.Effects = DragDropEffects.Copy;
    }

    private void IslandContainer_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (!_settingsService.Current.EnableDragDropClipboard || _isDraggingOutOfShelf)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Handled = true;
        _isDragActive = true;
        UpdateDragHoverIndicators(e.GetPosition(IslandContainer));
        e.Effects = DragDropEffects.Copy;
    }

    private void UpdateDragHoverIndicators(Point pos)
    {
        double width = IslandContainer.ActualWidth > 0 ? IslandContainer.ActualWidth : DragHoverWidth;
        double ratio = Math.Clamp(pos.X / width, 0.0, 1.0);

        DragShelfIndicator.Visibility = Visibility.Visible;
        if (ratio < 0.24)
        {
            DragCopyIndicator.Visibility = Visibility.Visible;
            DragShareIndicator.Visibility = Visibility.Collapsed;
            DragShelfIndicator.Opacity = 0.45;
        }
        else if (ratio > 0.76)
        {
            DragCopyIndicator.Visibility = Visibility.Collapsed;
            DragShareIndicator.Visibility = Visibility.Visible;
            DragShelfIndicator.Opacity = 0.45;
        }
        else
        {
            DragCopyIndicator.Visibility = Visibility.Collapsed;
            DragShareIndicator.Visibility = Visibility.Collapsed;
            DragShelfIndicator.Opacity = 1.0;
        }
    }

    private void IslandContainer_QueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (_isDragActive && e.Action == DragAction.Cancel)
        {
            ResetDragDropState();
        }
    }

    private void IslandContainer_PreviewDrop(object sender, DragEventArgs e)
    {
        if (!_settingsService.Current.EnableDragDropClipboard || _isDraggingOutOfShelf)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Handled = true;
        Point dropPos = e.GetPosition(IslandContainer);
        double width = IslandContainer.ActualWidth > 0 ? IslandContainer.ActualWidth : DragHoverWidth;
        double ratio = Math.Clamp(dropPos.X / width, 0.0, 1.0);
        App.Log($"PreviewDrop: ratio={ratio:F2}, Pos=({dropPos.X:F1}, {dropPos.Y:F1}), Formats={string.Join(", ", e.Data.GetFormats())}");

        DragCopyIndicator.Visibility = Visibility.Collapsed;
        DragShelfIndicator.Visibility = Visibility.Collapsed;
        DragShareIndicator.Visibility = Visibility.Collapsed;
        DragShelfIndicator.Visibility = Visibility.Collapsed;

        if (ratio < 0.24)
        {
            BeginDropFeedback();
            ExecuteCopyDrop(e.Data);
        }
        else if (ratio > 0.76)
        {
            BeginDropFeedback();
            ExecuteShareDrop(e.Data);
        }
        else
        {
            AddDroppedItemsToShelf(e.Data);
        }
    }

    private void AddDroppedItemsToShelf(IDataObject data)
    {
        try
        {
            if (ShelfItemsList.ItemsSource == null)
            {
                ShelfItemsList.ItemsSource = _shelfItems;
            }

            bool added = false;

            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                if (data.GetData(DataFormats.FileDrop) is string[] files)
                {
                    foreach (string file in files)
                    {
                        if (string.IsNullOrWhiteSpace(file)) continue;
                        if (_shelfItems.Any(i => string.Equals(i.FilePath, file, StringComparison.OrdinalIgnoreCase)))
                            continue;

                        System.Windows.Media.ImageSource? thumb = null;
                        if (IsImageExtension(Path.GetExtension(file)) && File.Exists(file))
                        {
                            try
                            {
                                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                                bmp.BeginInit();
                                bmp.DecodePixelWidth = 64;
                                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                bmp.UriSource = new Uri(file);
                                bmp.EndInit();
                                bmp.Freeze();
                                thumb = bmp;
                            }
                            catch { }
                        }

                        thumb ??= NotificationWatcherService.TryLoadShellIcon(file);

                        string name = Path.GetFileName(file);
                        if (string.IsNullOrWhiteSpace(name)) name = file;

                        _shelfItems.Add(new ShelfItem
                        {
                            DisplayName = name,
                            ToolTipText = file,
                            FilePath = file,
                            Thumbnail = thumb
                        });
                        added = true;
                    }
                }
            }
            else if (data.GetDataPresent(DataFormats.Bitmap))
            {
                if (data.GetData(DataFormats.Bitmap) is System.Windows.Media.Imaging.BitmapSource bmp)
                {
                    if (!bmp.IsFrozen) bmp.Freeze();
                    _shelfItems.Add(new ShelfItem
                    {
                        DisplayName = $"Image {_shelfItems.Count + 1}",
                        ToolTipText = "Dropped Image",
                        ImageContent = bmp,
                        Thumbnail = bmp
                    });
                    added = true;
                }
            }
            else if (data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
            {
                string? text = (data.GetData(DataFormats.UnicodeText) as string) ?? (data.GetData(DataFormats.Text) as string);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    string preview = text.Trim().Replace("\r", " ").Replace("\n", " ");
                    _shelfItems.Add(new ShelfItem
                    {
                        DisplayName = preview.Length > 18 ? preview[..18] + "…" : preview,
                        ToolTipText = text,
                        TextContent = text,
                        Thumbnail = NotificationWatcherService.TryLoadShellIcon(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\notepad.exe")
                    });
                    added = true;
                }
            }

            _isDropFeedbackActive = false;
            _isDragActive = false;
            DragDropFeedbackOverlay.Visibility = Visibility.Collapsed;
            UpdateShelfHeader();

            if (added || _shelfItems.Count > 0)
            {
                _isExpanded = false;
                ExpandDock(IslandCategory.LiveClipboard);
            }
            else
            {
                ResetDragDropState();
            }
        }
        catch (Exception ex)
        {
            App.Log($"AddDroppedItemsToShelf error: {ex.Message}");
            ResetDragDropState();
        }
    }

    private void UpdateShelfHeader()
    {
        ShelfHeaderCountText.Text = _shelfItems.Count == 1 ? "1 item" : $"{_shelfItems.Count} items";
    }

    private void ShelfItemCard_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ShelfItem item)
        {
            _shelfDragStartPoint = e.GetPosition(this);
            _shelfDragCandidate = item;
        }
    }

    private void ShelfItemCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _shelfDragCandidate == null) return;
        Point pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _shelfDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _shelfDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ShelfItem item = _shelfDragCandidate;
        _shelfDragCandidate = null;
        if (sender is DependencyObject dragSource)
        {
            var dataObj = new DataObject();
            if (!string.IsNullOrEmpty(item.FilePath))
            {
                dataObj.SetData(DataFormats.FileDrop, new[] { item.FilePath });
            }
            else if (item.ImageContent != null)
            {
                dataObj.SetData(DataFormats.Bitmap, item.ImageContent);
            }
            else if (!string.IsNullOrEmpty(item.TextContent))
            {
                dataObj.SetData(DataFormats.UnicodeText, item.TextContent);
            }
            else
            {
                return;
            }

            _isDraggingOutOfShelf = true;
            try
            {
                DragDrop.DoDragDrop(dragSource, dataObj, DragDropEffects.Copy);
            }
            finally
            {
                _isDraggingOutOfShelf = false;
            }
        }
    }

    private void RemoveShelfItem_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement fe && fe.Tag is ShelfItem item)
        {
            _shelfItems.Remove(item);
            UpdateShelfHeader();
            if (_shelfItems.Count == 0)
            {
                CollapseDock();
                UpdateCompactViewVisibility();
            }
        }
    }

    private void ShelfCopyAll_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfItems.Count == 0) return;
        try
        {
            var files = _shelfItems.Where(i => !string.IsNullOrEmpty(i.FilePath)).Select(i => i.FilePath!).ToArray();
            if (files.Length > 0)
            {
                var col = new System.Collections.Specialized.StringCollection();
                col.AddRange(files);
                System.Windows.Clipboard.SetFileDropList(col);
            }
            else if (_shelfItems.FirstOrDefault(i => i.ImageContent != null) is { ImageContent: not null } imgItem)
            {
                System.Windows.Clipboard.SetImage(imgItem.ImageContent);
            }
            else
            {
                string joined = string.Join(Environment.NewLine, _shelfItems.Where(i => i.TextContent != null).Select(i => i.TextContent));
                if (!string.IsNullOrEmpty(joined)) System.Windows.Clipboard.SetText(joined);
            }

            BeginDropFeedback();
            DragCopiedSuccessIndicator.Visibility = Visibility.Visible;
            CompleteDropFeedback();
        }
        catch (Exception ex)
        {
            App.Log($"ShelfCopyAll error: {ex.Message}");
        }
    }

    private void ShelfShareAll_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfItems.Count == 0) return;
        string? firstFile = _shelfItems.FirstOrDefault(i => !string.IsNullOrEmpty(i.FilePath))?.FilePath;
        string? text = firstFile == null
            ? string.Join(Environment.NewLine, _shelfItems.Where(i => i.TextContent != null).Select(i => i.TextContent))
            : null;
        OpenWindowsShareDialog(firstFile, text);
    }

    private void ShelfClear_Click(object sender, RoutedEventArgs e)
    {
        _shelfItems.Clear();
        UpdateShelfHeader();
        CollapseDock();
        UpdateCompactViewVisibility();
    }

    private async void ExecuteCopyDrop(IDataObject data)
    {
        try
        {
            bool copied = false;
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[]?)data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    bool isImage = files.Length == 1 && IsImageExtension(Path.GetExtension(files[0]));
                    if (isImage && File.Exists(files[0]))
                    {
                        try
                        {
                            var bmp = new System.Windows.Media.Imaging.BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                            bmp.UriSource = new Uri(files[0]);
                            bmp.EndInit();
                            bmp.Freeze();

                            // Put pixels, rather than a file reference, on the standard
                            // clipboard. This lets paste targets and clipboard history
                            // receive an actual image instead of a filesystem path.
                            System.Windows.Clipboard.SetImage(bmp);

                            var imagePackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
                            var imageFile = await StorageFile.GetFileFromPathAsync(files[0]);
                            imagePackage.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(imageFile));
                            Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(imagePackage,
                                new ClipboardContentOptions { IsAllowedInHistory = true, IsRoamable = true });
                            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
                            App.Log($"Copied image pixels to clipboard: {files[0]}");
                        }
                        catch (Exception imageEx)
                        {
                            App.Log($"Image clipboard copy error: {imageEx.Message}");
                        }
                    }
                    else
                    {
                        // Files retain their native file-drop representation.
                        var fileCollection = new System.Collections.Specialized.StringCollection();
                        fileCollection.AddRange(files);
                        var dataObj = new System.Windows.DataObject();
                        dataObj.SetFileDropList(fileCollection);
                        dataObj.SetText(string.Join(Environment.NewLine, files));
                        System.Windows.Clipboard.SetDataObject(dataObj, true);

                        try
                        {
                            var filePackage = new Windows.ApplicationModel.DataTransfer.DataPackage();
                            filePackage.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
                            var items = new System.Collections.Generic.List<IStorageItem>();
                            foreach (var f in files)
                            {
                                if (File.Exists(f)) items.Add(await StorageFile.GetFileFromPathAsync(f));
                                else if (Directory.Exists(f)) items.Add(await StorageFolder.GetFolderFromPathAsync(f));
                            }
                            if (items.Count > 0)
                            {
                                filePackage.SetStorageItems(items);
                            }
                            filePackage.SetText(string.Join(Environment.NewLine, files));
                            Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(filePackage,
                                new ClipboardContentOptions { IsAllowedInHistory = true, IsRoamable = true });
                            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
                        }
                        catch (Exception fileEx)
                        {
                            App.Log($"File clipboard history copy error: {fileEx.Message}");
                        }
                        copied = true;
                    }

                    App.Log($"Copied {files.Length} files to clipboard: {string.Join(", ", files)}");
                }
            }
            else if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                string? text = data.GetData(DataFormats.UnicodeText) as string;
                if (!string.IsNullOrEmpty(text))
                {
                    System.Windows.Clipboard.SetText(text);
                    try
                    {
                        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                        dp.SetText(text);
                        var options = new ClipboardContentOptions
                        {
                            IsAllowedInHistory = true,
                            IsRoamable = true
                        };
                        Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(dp, options);
                        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
                    }
                    catch { }

                    copied = true;
                    App.Log($"Copied UnicodeText to clipboard ({text.Length} chars)");
                }
            }
            else if (data.GetDataPresent(DataFormats.Text))
            {
                string? text = data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrEmpty(text))
                {
                    System.Windows.Clipboard.SetText(text);
                    try
                    {
                        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                        dp.SetText(text);
                        var options = new ClipboardContentOptions
                        {
                            IsAllowedInHistory = true,
                            IsRoamable = true
                        };
                        Windows.ApplicationModel.DataTransfer.Clipboard.SetContentWithOptions(dp, options);
                        Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
                    }
                    catch { }

                    copied = true;
                    App.Log($"Copied Text to clipboard ({text.Length} chars)");
                }
            }
            else if (data.GetDataPresent(DataFormats.Bitmap))
            {
                var bmp = data.GetData(DataFormats.Bitmap) as BitmapSource;
                if (bmp != null)
                {
                    System.Windows.Clipboard.SetImage(bmp);
                    copied = true;
                    App.Log("Copied image to clipboard");
                }
            }

            if (copied)
            {
                // Pop out confirmed "Copied" on its own surface, never over media controls.
                DragCopiedSuccessIndicator.Visibility = Visibility.Visible;
                DragShareSuccessIndicator.Visibility = Visibility.Collapsed;
                CompleteDropFeedback();
            }
            else
            {
                ResetDragDropState();
            }
        }
        catch (Exception ex)
        {
            App.Log($"Error executing copy drop: {ex.Message}");
            ResetDragDropState();
        }
    }

    private void ExecuteShareDrop(IDataObject data)
    {
        try
        {
            DragShareSuccessIndicator.Visibility = Visibility.Visible;
            DragCopiedSuccessIndicator.Visibility = Visibility.Collapsed;

            // Extract file or text to share
            string? firstFile = null;
            string? textContent = null;

            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[]?)data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    firstFile = files[0];
                    App.Log($"Share dropped file: {firstFile}");
                }
            }
            else if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                textContent = data.GetData(DataFormats.UnicodeText) as string;
                App.Log("Share dropped text");
            }
            else if (data.GetDataPresent(DataFormats.Text))
            {
                textContent = data.GetData(DataFormats.Text) as string;
                App.Log("Share dropped text");
            }

            // Launch Windows native Share Menu
            OpenWindowsShareDialog(firstFile, textContent);
            CompleteDropFeedback();
        }
        catch (Exception ex)
        {
            App.Log($"Error executing share drop: {ex.Message}");
            ResetDragDropState();
        }
    }

    private void OpenWindowsShareDialog(string? filePath, string? textContent)
    {
        try
        {
            App.Log($"OpenWindowsShareDialog: filePath='{filePath}', textContent='{textContent}'");
            IntPtr hostHwnd = new WindowInteropHelper(this).Handle;
            if (hostHwnd == IntPtr.Zero)
            {
                App.Log("Share sheet could not open because the notch window has no handle.");
                return;
            }

            Guid dtmIid = new Guid("a5caee9b-8708-49d1-8d36-67d25a8da00c");
            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            IntPtr pDtm = interop.GetForWindow(hostHwnd, ref dtmIid);
            var dtm = WinRT.MarshalInterface<DataTransferManager>.FromAbi(pDtm);

            dtm.DataRequested += async (sender, args) =>
            {
                var deferral = args.Request.GetDeferral();
                try
                {
                    if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                    {
                        args.Request.Data.Properties.Title = Path.GetFileName(filePath);
                        var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
                        args.Request.Data.SetStorageItems(new[] { storageFile });
                        App.Log($"Share Sheet: attached storage file '{filePath}'");
                    }
                    else if (!string.IsNullOrEmpty(textContent))
                    {
                        args.Request.Data.Properties.Title = "Shared Text";
                        args.Request.Data.SetText(textContent);
                    }
                }
                catch (Exception dataEx)
                {
                    App.Log($"Share data error: {dataEx.Message}");
                }
                finally
                {
                    deferral.Complete();
                }
            };

            WindowHelper.SetActivationEnabled(this, true);
            Activate();
            interop.ShowShareUIForWindow(hostHwnd);
            App.Log("Requested native Windows Share UI from the notch window.");
            _ = CenterNativeShareSheetAsync(hostHwnd);
        }
        catch (Exception ex)
        {
            App.Log($"Share invocation error: {ex.Message}");
        }
    }

    private static async Task CenterNativeShareSheetAsync(IntPtr shareHostHwnd)
    {
        // The Share system dialog is created asynchronously by the shell. Retry briefly
        // until its owned window exists, then center that actual window in the host's
        // monitor work area. Windows Share ignores the host's y coordinate when placing
        // the sheet, so move the created system window itself.
        for (int attempt = 0; attempt < 16; attempt++)
        {
            await Task.Delay(125);
            IntPtr shareSheet = IntPtr.Zero;
            EnumWindows((candidate, _) =>
            {
                if (!IsWindowVisible(candidate) || candidate == shareHostHwnd)
                {
                    return true;
                }

                bool isOwnedByHost = GetWindow(candidate, GwOwner) == shareHostHwnd;
                var title = new StringBuilder(64);
                GetWindowText(candidate, title, title.Capacity);
                if (isOwnedByHost || string.Equals(title.ToString(), "Share", StringComparison.OrdinalIgnoreCase))
                {
                    shareSheet = candidate;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (shareSheet == IntPtr.Zero || !GetWindowRect(shareSheet, out var shareRect))
            {
                continue;
            }

            int width = shareRect.Right - shareRect.Left;
            int height = shareRect.Bottom - shareRect.Top;
            IntPtr monitor = MonitorFromWindow(shareHostHwnd, MonitorDefaultToNearest);
            var monitorInfo = new NativeMonitorInfo { Size = Marshal.SizeOf<NativeMonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo)) continue;
            int hostCenterX = (monitorInfo.Work.Left + monitorInfo.Work.Right) / 2;
            int hostCenterY = (monitorInfo.Work.Top + monitorInfo.Work.Bottom) / 2;
            SetWindowPos(shareSheet, IntPtr.Zero,
                hostCenterX - (width / 2),
                hostCenterY - (height / 2),
                0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            App.Log($"Centered native Windows Share UI on pass {attempt + 1}.");
        }

        App.Log("Finished native Windows Share UI centering passes.");
    }

    private static bool IsImageExtension(string? ext)
    {
        if (string.IsNullOrEmpty(ext)) return false;
        ext = ext.ToLowerInvariant();
        return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp" || ext == ".gif";
    }

    private void ResetDragDropState()
    {
        _isDropFeedbackActive = false;
        _isDragActive = false;
        DragDropFeedbackOverlay.Visibility = Visibility.Collapsed;
        DragCopyIndicator.Visibility = Visibility.Collapsed;
        DragShelfIndicator.Visibility = Visibility.Collapsed;
        DragShareIndicator.Visibility = Visibility.Collapsed;
        DragCopiedSuccessIndicator.Visibility = Visibility.Collapsed;
        DragShareSuccessIndicator.Visibility = Visibility.Collapsed;

        CompactView.Visibility = Visibility.Visible;
        UpdateCompactViewVisibility();
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
    }

    private void BeginDropFeedback()
    {
        _isDropFeedbackActive = true;
        _isDragActive = false;
        _dragDropFeedbackTimer.Stop();
        _isExpanded = false;
        CompactView.BeginAnimation(OpacityProperty, null);
        ExpandedContainer.BeginAnimation(OpacityProperty, null);
        IslandContainer.BeginAnimation(WidthProperty, null);
        IslandContainer.BeginAnimation(HeightProperty, null);
        CompactView.Opacity = 0.0;
        ExpandedContainer.Opacity = 0.0;
        CompactView.Visibility = Visibility.Collapsed;
        ExpandedContainer.Visibility = Visibility.Collapsed;
        DetachedBubbleContainer.Visibility = Visibility.Collapsed;
        DetachedLeftContainer.Visibility = Visibility.Collapsed;
        DragDropFeedbackOverlay.Visibility = Visibility.Visible;
        DragDropFeedbackOverlay.Opacity = 1.0;
        IslandContainer.Width = DragHoverWidth;
        IslandContainer.Height = DragHoverHeight;
        DragCopyIndicator.Visibility = Visibility.Collapsed;
        DragShelfIndicator.Visibility = Visibility.Collapsed;
        DragShareIndicator.Visibility = Visibility.Collapsed;
        DragCopiedSuccessIndicator.Visibility = Visibility.Collapsed;
        DragShareSuccessIndicator.Visibility = Visibility.Collapsed;
    }

    private void CompleteDropFeedback()
    {
        _isDropFeedbackActive = true;
        _isDragActive = false;
        _isExpanded = false;
        CompactView.BeginAnimation(OpacityProperty, null);
        ExpandedContainer.BeginAnimation(OpacityProperty, null);
        CompactView.Opacity = 0.0;
        ExpandedContainer.Opacity = 0.0;
        CompactView.Visibility = Visibility.Collapsed;
        ExpandedContainer.Visibility = Visibility.Collapsed;
        DragDropFeedbackOverlay.Visibility = Visibility.Visible;
        DragDropFeedbackOverlay.Opacity = 1.0;
        _dragDropFeedbackTimer.Stop();
        _dragDropFeedbackTimer.Start();
    }

    #endregion
}
