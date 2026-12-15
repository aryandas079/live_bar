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
    private readonly ClipboardWatcherService _clipboardService;
    private readonly NotificationWatcherService _notificationService;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _autoCollapseTimer;
    private readonly DispatcherTimer _chargingAlertTimer;
    private readonly DispatcherTimer _notificationAlertTimer;
    private readonly DispatcherTimer _unlockAlertTimer;
    private readonly DispatcherTimer _topMostTimer;
    private readonly DispatcherTimer _webcamHoverTimer;
    private readonly DispatcherTimer _eventHoverExitTimer;
    private readonly LyricsService _lyricsService;
    private bool _isHoverRevealed = false;
    private bool _isDockHiding = false;
    private int _webcamHoverConsecutiveHits = 0;
    private DateTime? _obscuredHoverLeaveSinceUtc = null;
    private bool IsWindowMaximizedOrFullScreen =>
        (_settingsService?.Current.HideInMaximizedOrFullScreen ?? true) &&
        (_appStateTracker?.IsMaximizedOrFullScreen ?? false);
    // A finished timer has to be seen, even over a full-screen app.
    // A ringing call or a finished timer must be seen, even while a full-screen app has focus.
    private bool CanAutoShowDock => !IsWindowMaximizedOrFullScreen || _isHoverRevealed ||
        _notchTimer.State == TimerState.Finished || _ringingCall != null;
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
    private const double CompactPowerEfficiencyWidth = 250.0;
    private const double CompactPowerBalancedWidth = 200.0;
    private const double CompactPowerPerformanceWidth = 235.0;
    private const double CompactHeight = 36.0;
    private const double ExpandedWidth = 460.0;
    private const double ExpandedHeight = 86.0;
    private static readonly TimeSpan HoverExitGracePeriod = TimeSpan.FromMilliseconds(95);
    private static readonly TimeSpan DockContentFadeDuration = TimeSpan.FromMilliseconds(120);

    private bool _isExplicitExit = false;
    private uint _msgTaskbarCreated = 0;

    private bool _isChargingAlertActive = false;
    private bool _isNotificationAlertActive = false;
    private bool _isUnlockAlertActive = false;
    private bool _isSilentRingAlertActive = false;
    private bool _isDndAlertActive = false;
    private bool _isNightModeAlertActive = false;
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
    private readonly BluetoothWatcherService _bluetoothService;
    private readonly WifiActivityService _wifiService;
    private readonly PowerModeWatcherService _powerModeService;
    private readonly WeatherService _weatherService;
    private bool _lastMuteState = false;
    private bool _muteStateInitialized = false;

    private readonly CalendarWatcher _calendar = new();
    private readonly TransferWatcher _transferWatcher = new();
    private readonly NetworkMonitor _networkMonitor = new();
    private readonly RecordingWatcher _recordingWatcher = new();
    private RecordingState _recording = RecordingState.None;
    private readonly FileCopyWatcher _copyWatcher = new();
    private IReadOnlyList<BackgroundTransfer> _transferList = [];
    private readonly SystemMonitor _systemMonitor = new();
    private SystemStats? _systemStats;
    private bool HasTransfers => _transferList.Count > 0;
    private readonly NotchTimer _notchTimer = new();
    private readonly DispatcherTimer _timerTick = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _timerAlarm = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _timerSetupCloseTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(700) };
    private int _timerAlarmRepeats;
    private bool _isTimerHovered;
    private bool _isTimerSetupOpen;
    private bool _showActivityList;
    private DispatcherTimer? _mediaTick;
    private DispatcherTimer? _activityListTimer;
    private bool IsTimerEnabled => _settingsService?.Current.EnableTimer ?? true;
    private bool ShowsTimer => IsTimerEnabled && (_isTimerSetupOpen || _notchTimer.IsActive);
    private bool IsTimerUrgent => IsTimerEnabled && (_isTimerSetupOpen || _notchTimer.State == TimerState.Finished);
    private readonly SpringSize _notchSize;
    private readonly TranslateTransform _notchSlide = new();
    private FrameworkElement? _shownCategoryView;
    private bool _isEventHovered;
    private bool HasUpcomingEvent =>
        (_settingsService?.Current.EnableNotifications ?? true) && _calendar.Current != null;
    // Wi-Fi and hotspot are persistent background activities. The alert flag only
    // controls the initial glimpse animation; it must never erase the active state.
    private bool IsWifiActivityActive => (_settingsService?.Current.EnableWifi ?? true) && (_isWifiConnected || _isHotspotActive);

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
            return count;
        }
    }

    private bool HasActiveContent =>
        _ringingCall != null ||
        IsRecordingShown ||
        HasTransfers ||
        ShowsTimer ||
        HasUpcomingEvent ||
        _isBluetoothAlertActive ||
        _isPowerModeAlertActive ||
        _isUnlockAlertActive ||
        _isSilentRingAlertActive ||
        _isDndAlertActive ||
        _isNightModeAlertActive ||
        IsMusicActive ||
        IsWifiActivityActive ||
        _isChargingAlertActive ||
        _isNotificationAlertActive;

    private bool HasActiveAlert =>
        _ringingCall != null ||
        IsTimerUrgent ||
        _isWifiAlertActive ||
        _isPowerModeAlertActive ||
        _isNotificationAlertActive ||
        _isBluetoothAlertActive ||
        _isUnlockAlertActive ||
        _isSilentRingAlertActive ||
        _isDndAlertActive ||
        _isNightModeAlertActive ||
        _isChargingAlertActive;

    private double CurrentCompactHeight
    {
        get
        {
            return _settingsService?.Current.CompactHeight ?? CompactHeight;
        }
    }

    private double CurrentCompactWidth
    {
        get
        {
            double baseWidth;
            if (_ringingCall != null || IsTimerUrgent)
            {
                // The timer view measures itself; AnimateIsland grows the notch to fit.
                baseWidth = CompactDefaultWidth;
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
            else if (IsRecordingShown)
            {
                baseWidth = CompactRecordingView.IsActionsOpen ? 100.0 : 56.0;
            }
            else if (_isBluetoothAlertActive)
            {
                baseWidth = 240.0;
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
            else if (ShowsTimer || HasUpcomingEvent)
            {
                // The event view measures itself; AnimateIsland grows the notch to fit.
                baseWidth = CompactDefaultWidth;
            }
            else if (IsMusicActive)
            {
                baseWidth = CompactMediaWidth;
            }
            else
            {
                baseWidth = CompactDefaultWidth;
            }

            // Keep the activity's space requirements, while applying the user's
            // compact-width adjustment to every activity as well as the idle notch.
            return Math.Max(120.0, baseWidth +
                (_settingsService?.Current.CompactWidth ?? CompactDefaultWidth) - CompactDefaultWidth);
        }
    }

    public MainWindow()
    {
        App.Log("MainWindow constructor started");
        try
        {
            InitializeComponent();
            App.Log("MainWindow InitializeComponent finished");
            _notchSize = new SpringSize(IslandContainer);
            IslandContainer.RenderTransform = _notchSlide;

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
            _clipboardService = new ClipboardWatcherService();
            _notificationService = new NotificationWatcherService();
            _focusAssistService = new FocusAssistWatcherService();
            _nightLightService = new NightLightWatcherService();
            _bluetoothService = new BluetoothWatcherService();
            _wifiService = new WifiActivityService();

            App.Log("Hooking service events...");
            _mediaManager.TrackChanged += OnTrackChanged;
            _volumeManager.VolumeChanged += OnVolumeChanged;
            _powerService.PowerStatusChanged += OnPowerStatusChanged;
            _powerService.ChargingConnected += OnChargingConnected;
            _powerService.BatteryAlert += OnBatteryAlert;
            _clipboardService.ClipboardTextChanged += OnClipboardTextChanged;
            _notificationService.NotificationReceived += OnNotificationReceived;
            _notificationService.NotificationsChanged += OnNotificationsChanged;
            _notificationService.ActionsDiscovered += OnNotificationActionsDiscovered;
            _focusAssistService.FocusAssistChanged += OnFocusAssistChanged;
            _nightLightService.NightModeChanged += OnNightModeChanged;
            _bluetoothService.DeviceConnected += OnBluetoothDeviceConnected;
            _wifiService.StateChanged += OnWifiActivityStateChanged;
            _powerModeService = new PowerModeWatcherService();
            _powerModeService.PowerModeChanged += OnPowerModeChanged;
            _calendar.Changed += () => Dispatcher.BeginInvoke(OnCalendarChanged);
            _transferWatcher.Changed += () => Dispatcher.BeginInvoke(OnTransfersChanged);
            _copyWatcher.Changed += () => Dispatcher.BeginInvoke(OnTransfersChanged);
            _recordingWatcher.Changed += () => Dispatcher.BeginInvoke(OnRecordingChanged);
            ExpandedRecordingControls.PauseRequested += () => Task.Run(() => RecordingActions.Pause());
            ExpandedRecordingControls.StopRequested += () => Task.Run(() => RecordingActions.Stop());
            CompactRecordingView.PauseRequested += () => Task.Run(() => RecordingActions.Pause());
            CompactRecordingView.StopRequested += () => Task.Run(() => RecordingActions.Stop());
            CompactRecordingView.ActionsToggled += () => UpdateCompactViewVisibility();
            _systemMonitor.Changed += () => Dispatcher.BeginInvoke(OnSystemStatsChanged);
            _networkMonitor.Changed += () => Dispatcher.BeginInvoke(new Action(() => ViewTransfers.UpdateNetwork(_networkMonitor.Current)));
            CompactCalendarView.Opened += OpenUpcomingEvent;
            CompactCallView.AcceptRequested += () => OnCallAction(accept: true);
            CompactCallView.DeclineRequested += () => OnCallAction(accept: false);
            _mediaTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _mediaTick.Tick += (_, _) => UpdateMediaProgress();
            _mediaTick.Start();
            CompactActivityList.ActivityChosen += OnActivityChosen;
            _activityListTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _activityListTimer.Tick += (_, _) => { _activityListTimer.Stop(); _showActivityList = false; UpdateCompactViewVisibility(); };
            InitializeTimer();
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
                    _calendar.Start();
                    if (_settingsService.Current.EnableTransfers) _transferWatcher.Start();
                    if (_settingsService.Current.EnableFileCopyProgress) _copyWatcher.Start();
                    if (_settingsService.Current.EnableRecordingIndicator) _recordingWatcher.Start();
                    _systemMonitor.Start();
                    _networkMonitor.Start();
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
                // The card leaves after 5 seconds, even under the pointer. It stays only while a reply
                // is being written or sent, so the reply is not lost.
                if (_isNotificationReplying || _notificationBusy)
                {
                    _notificationAlertTimer.Start();
                    return;
                }

                // Disappear after exactly 5s once shown
                EndNotificationAlert(dismissFromWindows: true);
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

            _eventHoverExitTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(140)
            };
            _eventHoverExitTimer.Tick += (_, _) =>
            {
                _eventHoverExitTimer.Stop();
                if (IsPointerOverDock) return;
                SetEventHover(false);
                SetTimerHover(false);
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
                if (!_isBluetoothAlertActive) return;
                if (_isExpanded)
                {
                    EndBluetoothAlert();
                    UpdateCompactViewVisibility();
                    return;
                }

                var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(160));
                fadeOut.Completed += (s2, e2) =>
                {
                    EndBluetoothAlert();
                    UpdateCompactViewVisibility();
                };
                CompactBluetoothCard.BeginAnimation(OpacityProperty, fadeOut);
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


    }

    private void HideDockSmooth()
    {
        if (!IsWindowMaximizedOrFullScreen || _notchTimer.State == TimerState.Finished || _ringingCall != null) return;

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
        SlideNotch(-10, 120);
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

        if (startOpacity == 0.0)
        {
            _notchSlide.BeginAnimation(TranslateTransform.YProperty, null);
            _notchSlide.Y = 0;
            _notchSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
        }
        else SlideNotch(0, 160);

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
    private string? _lastAppliedNotchTheme;
    private IslandSettings? _lastAppliedSettings;

    private void ApplyUserSettings(IslandSettings settings, bool syncWeather)
    {
        ApplyMonitorSettings(settings);
        var previousSettings = _lastAppliedSettings;
        _lastAppliedSettings = settings;
        if (!settings.RevealOnWebcamHover)
        {
            _isHoverRevealed = false;
            _webcamHoverConsecutiveHits = 0;
        }
        if (!settings.AutoExpandOnHover)
        {
            SetEventHover(false);
            if (_expandedByHover) CollapseDock();
        }
        _isNotchMode = settings.IsNotchAttachedMode;
        IslandNotch.IsNotchMode = _isNotchMode;
        IslandShadow.IsNotchMode = _isNotchMode;
        GlideWindowTo(_isNotchMode ? 0 : 8);

        double cornerRadius = Math.Clamp(settings.CornerRadius, 8.0, 24.0);
        IslandNotch.CornerRadius = cornerRadius;
        IslandShadow.CornerRadius = cornerRadius;
        IslandShadow.Visibility = settings.ShowShadow ? Visibility.Visible : Visibility.Collapsed;
        IslandContainer.AllowDrop = settings.EnableDragDropClipboard;
        foreach (WifiNetworkGlyph glyph in new[]
                 { MediaWifiStatusGlyph, ClockWifiStatusGlyph })
            glyph.Visibility = IsWifiActivityActive ? Visibility.Visible : Visibility.Collapsed;

        if (_lastAppliedStartup != settings.LaunchOnStartup)
        {
            bool applied = settings.LaunchOnStartup
                ? AutoStartService.EnsureAutoStartRegistered()
                : AutoStartService.DisableAutoStart();
            if (applied) _lastAppliedStartup = settings.LaunchOnStartup;
        }

        if (!string.Equals(_lastAppliedNotchTheme, settings.NotchTheme, StringComparison.OrdinalIgnoreCase))
        {
            _lastAppliedNotchTheme = settings.NotchTheme;
            _themeService.SetNotchTheme(settings.NotchTheme);
            ApplyThemeResources();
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
        }
        if (!settings.EnableMediaAndLyrics)
        {
            CompactEqualizer.IsPlaying = SplitEqualizer.IsPlaying = false;
            _lyricsService.LoadTrack(string.Empty, string.Empty, TimeSpan.Zero, false, false);
            ExpandedLyricsButton.Visibility = Visibility.Collapsed;
        }
        if (!settings.EnableWifi)
        {
            _isWifiAlertActive = false;
            _wifiAlertTimer.Stop();
        }
        if (settings.EnableTransfers) _transferWatcher.Start();
        else _transferWatcher.Stop();
        if (settings.EnableFileCopyProgress) _copyWatcher.Start();
        else _copyWatcher.Stop();
        if (settings.EnableRecordingIndicator) _recordingWatcher.Start();
        else _recordingWatcher.Stop();
        if (!settings.EnableTimer)
        {
            _isTimerSetupOpen = false;
            _notchTimer.Cancel();
        }
        if (!settings.EnableDragDropClipboard)
        {
            _clipboardFeedbackTimer.Stop();
            if (IsFeedbackSurfaceActive) ResetDragDropState();
        }

        if (_isExpanded && !IsCategoryEnabled(_activeCategory, settings))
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
        UpdateCompactViewVisibility();
        if (!_isExpanded)
        {
            AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
        }
    }

    private static bool IsCategoryEnabled(IslandCategory category, IslandSettings settings) => category switch
    {
        IslandCategory.MediaPlayback or IslandCategory.LiveLyrics => settings.EnableMediaAndLyrics,
        IslandCategory.AppNotification => settings.EnableNotifications,
        IslandCategory.DeviceBattery or IslandCategory.ChargingAnimation => settings.EnableBatteryAndPower,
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

        if (_themeService.NotchThemeMode == "Translucent")
        {
            IslandShadowEffect.Color = Colors.Black;
            IslandShadowEffect.Opacity = 0.42;
            IslandShadowEffect.BlurRadius = 18;
            IslandShadow.Fill = Brushes.Transparent;
            IslandShadow.Stroke = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));
            IslandShadow.StrokeThickness = 2.5;
        }
        else if (!_themeService.IsDarkTheme)
        {
            IslandShadowEffect.Color = Color.FromArgb(255, 60, 60, 70);
            IslandShadowEffect.Opacity = 0.25;
            IslandShadowEffect.BlurRadius = 18;
            IslandShadow.Fill = new SolidColorBrush(Color.FromRgb(220, 220, 225));
            IslandShadow.StrokeThickness = 0;
        }
        else
        {
            IslandShadowEffect.Color = Colors.Black;
            IslandShadowEffect.Opacity = 0.55;
            IslandShadowEffect.BlurRadius = 22;
            IslandShadow.Fill = new SolidColorBrush(Colors.Black);
            IslandShadow.StrokeThickness = 0;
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

    private void GlideWindowTo(double top)
    {
        double from = Top;
        BeginAnimation(TopProperty, null);
        Top = top;
        if (!IsLoaded || double.IsNaN(from) || from == top) return;
        BeginAnimation(TopProperty, new DoubleAnimation(from, top, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    private void SlideNotch(double to, int milliseconds) =>
        _notchSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });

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
        _notchSize.JumpTo(CurrentCompactWidth, CurrentCompactHeight);
        ApplyUserSettings(_settingsService.Current, syncWeather: true);
        _volumeManager.PollVolumeState(forceNotify: true);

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

        if (_activeCategory == IslandCategory.LiveLyrics || IsFeedbackSurfaceActive)
        {
            return;
        }

        _eventHoverExitTimer.Stop();
        _timerSetupCloseTimer.Stop();
        if (!_isExpanded && CompactTimerView.Visibility == Visibility.Visible)
        {
            IslandContainer.Cursor = Cursors.Hand;
            if (_settingsService.Current.AutoExpandOnHover) SetTimerHover(true);
            return;
        }
        if (!_isExpanded && CompactCalendarView.Visibility == Visibility.Visible)
        {
            IslandContainer.Cursor = Cursors.Hand;
            if (_settingsService.Current.AutoExpandOnHover) SetEventHover(true);
            return;
        }

        IslandContainer.Cursor = (IsMusicActive || _isBluetoothAlertActive || HasActiveAlert) ? Cursors.Hand : Cursors.Arrow;

        if (!_settingsService.Current.AutoExpandOnHover)
        {
            return;
        }

        if (!_isExpanded)
        {
            if (IsMusicActive || _isNotificationAlertActive || _isChargingAlertActive ||
                (_shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard))
            {
                ExpandDock(fromHover: true);
            }
        }
    }

    private bool IsPointerOverDock => IslandContainer.IsMouseOver;

    /// <summary>Set when the user opens a panel by clicking it, so leaving the notch does not close it at once.</summary>
    private bool _clickOpened;

    private bool CanAutoCollapse => _isExpanded && !_isPinned && !_isDraggingSlider &&
        !IsFeedbackSurfaceActive && _activeCategory != IslandCategory.LiveLyrics &&
        !(_activeCategory == IslandCategory.AppNotification && _isNotificationAlertActive) &&

        (_activeCategory != IslandCategory.IdleClockWeather || IdleWeatherSettingsPanel.Visibility != Visibility.Visible);

    private void OnIslandMouseLeave(object sender, MouseEventArgs e)
    {
        if ((_isEventHovered || _isTimerHovered) && !_eventHoverExitTimer.IsEnabled) _eventHoverExitTimer.Start();
        if (_isTimerSetupOpen) _timerSetupCloseTimer.Start();
        ScheduleHoverCollapse();
    }

    private void ScheduleHoverCollapse()
    {
        if (!CanAutoCollapse) return;

        _autoCollapseTimer.Stop();
        _autoCollapseTimer.Start();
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

        if (e.ChangedButton == MouseButton.Right && Keyboard.Modifiers == ModifierKeys.None && IsTimerEnabled)
        {
            e.Handled = true;
            ToggleTimerSetup();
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
                if (CompactTimerView.Visibility == Visibility.Visible)
                {
                    // The setup and finished cards are answered with their buttons.
                    if (!IsTimerUrgent) SetTimerHover(!_isTimerHovered);
                    return;
                }
                if (CompactCalendarView.Visibility == Visibility.Visible)
                {
                    // The expanded card handles its own click; this toggles it from the compact form.
                    SetEventHover(!_isEventHovered);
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
        // A finished timer keeps the notch until it is answered.
        if (_notchTimer.State == TimerState.Finished && IsTimerEnabled) return;
        if (_ringingCall != null) return;
        _isTimerSetupOpen = false;

        if (preferredCategory.HasValue)
        {
            if (!IsCategoryEnabled(preferredCategory.Value, _settingsService.Current)) return;
            _activeCategory = preferredCategory.Value;
        }
        else if (_isNotificationAlertActive && _currentNotification != null)
        {
            _activeCategory = IslandCategory.AppNotification;
        }
        else if (_isChargingAlertActive)
        {
            _activeCategory = IslandCategory.DeviceBattery;
        }
        else if (IsSongPlaying)
        {
            _activeCategory = IslandCategory.MediaPlayback;
        }
        else if (_shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard)
        {
            _activeCategory = IslandCategory.LiveClipboard;
        }
        else
        {
            if (!_settingsService.Current.EnableWeatherAndClock && HasTransfers && _settingsService.Current.EnableTransfers)
            {
                // No clock card to hold the dropdown: open the transfers straight away.
                _activeCategory = IslandCategory.BackgroundTransfers;
            }
            else if (!_settingsService.Current.EnableWeatherAndClock)
            {
                // With no clock card to open, a click on the empty notch offers the timer.
                if (!fromHover && IsTimerEnabled && !_notchTimer.IsActive) ToggleTimerSetup();
                return;
            }
            else
            {
                _activeCategory = IslandCategory.IdleClockWeather;
            }
        }

        _isExpanded = true;
        SetEventHover(false, animate: false);
        _isTimerHovered = false;
        _expandedByHover = fromHover;

        CompactView.BeginAnimation(OpacityProperty, null);
        CompactView.Opacity = 0.0;
        CompactView.Visibility = Visibility.Collapsed;

        ExpandedContainer.Visibility = Visibility.Visible;
        ShowActiveCategoryView();
        Motion.Reveal(ExpandedContainer, 0.94);
    }

    private void CollapseDock()
    {
        _expandedByHover = false;
        _clickOpened = false;
        _autoCollapseTimer.Interval = HoverExitGracePeriod;
        if (IsFeedbackSurfaceActive) return;
        if (!_isExpanded) return;
        _isExpanded = false;

        if (_activeCategory == IslandCategory.LiveLyrics)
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
        Motion.Reveal(CompactView);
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

        if (_isExpanded && _activeCategory is IslandCategory.AppNotification &&
            (_notchSize.TargetWidth != targetWidth || _notchSize.TargetHeight != targetHeight))
            App.Log($"Popup sizing: {_activeCategory} {targetWidth:0}x{targetHeight:0}");

        _notchSize.MoveTo(targetWidth, targetHeight);
    }

    public void SwitchCategory(IslandCategory cat)
    {
        if (!IsCategoryEnabled(cat, _settingsService.Current)) return;
        _activeCategory = cat;
        ShowActiveCategoryView();
    }

    private void ShowActiveCategoryView()
    {
        SyncRecordingControls();
        if (IsFeedbackSurfaceActive) return;
        var previousView = _isExpanded ? _shownCategoryView : null;
        ViewMediaPlayback.Visibility = _activeCategory == IslandCategory.MediaPlayback ? Visibility.Visible : Visibility.Collapsed;
        ViewDeviceBattery.Visibility = _activeCategory == IslandCategory.DeviceBattery ? Visibility.Visible : Visibility.Collapsed;
        ViewAppNotification.Visibility = _activeCategory == IslandCategory.AppNotification ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveActivities.Visibility = _activeCategory == IslandCategory.LiveActivities ? Visibility.Visible : Visibility.Collapsed;
        ViewHardwareLevels.Visibility = _activeCategory == IslandCategory.HardwareVolumeBrightness ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveClipboard.Visibility = _activeCategory == IslandCategory.LiveClipboard ? Visibility.Visible : Visibility.Collapsed;
        ViewWindowSnapping.Visibility = _activeCategory == IslandCategory.WindowSnapping ? Visibility.Visible : Visibility.Collapsed;
        ViewLiveLyrics.Visibility = _activeCategory == IslandCategory.LiveLyrics ? Visibility.Visible : Visibility.Collapsed;
        ViewIdleClockWeather.Visibility = _activeCategory == IslandCategory.IdleClockWeather ? Visibility.Visible : Visibility.Collapsed;
        ViewTransfers.Visibility = _activeCategory == IslandCategory.BackgroundTransfers ? Visibility.Visible : Visibility.Collapsed;
        if (_activeCategory == IslandCategory.BackgroundTransfers)
        {
            ViewTransfers.ShowExpanded(_transferList, _systemStats);
        }
        if (_activeCategory == IslandCategory.IdleClockWeather)
        {
            UpdateIdleClockAndWeatherUI();
        }

        if (_isExpanded)
        {
            _shownCategoryView = GetActiveExpandedView();
            // Switching cards inside an open notch cross-fades; opening is animated by ExpandDock.
            if (previousView != null && _shownCategoryView != previousView && _shownCategoryView != null)
                Motion.Reveal(_shownCategoryView, 0.94);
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
        IslandCategory.MediaPlayback => ViewMediaPlayback,
        IslandCategory.DeviceBattery or IslandCategory.ChargingAnimation => ViewDeviceBattery,
        IslandCategory.LiveActivities => ViewLiveActivities,
        IslandCategory.HardwareVolumeBrightness => ViewHardwareLevels,
        IslandCategory.LiveClipboard => ViewLiveClipboard,
        IslandCategory.WindowSnapping => ViewWindowSnapping,
        IslandCategory.LiveLyrics => ViewLiveLyrics,
        IslandCategory.IdleClockWeather => ViewIdleClockWeather,
        IslandCategory.BackgroundTransfers => ViewTransfers,
        _ => null
    };

    private void ResizeExpandedDock()
    {
        if (!_isExpanded) return;
        var preferred = _activeCategory switch
        {
            IslandCategory.AppNotification => new Size(320, 76),
            IslandCategory.LiveLyrics => new Size(ExpandedLyricsWidth, ExpandedLyricsHeight),
            IslandCategory.IdleClockWeather => new Size(380, 86),
            IslandCategory.BackgroundTransfers => new Size(420, 86),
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

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableMediaAndLyrics) return;
            if (track.HasMedia)
            {
                ShowDockSmooth();
                WindowHelper.EnsureTopMost(this);

                if (!_isNotificationAlertActive && _activeCategory != IslandCategory.AppNotification && _activeCategory != IslandCategory.LiveLyrics)
                {
                    _activeCategory = IslandCategory.MediaPlayback;
                }


                // Lyrics come from any source that reports a track and artist: web players in a browser
                // and desktop or Store apps alike. Only a source without an artist has no lookup.
                _lyricsService.LoadTrack(track.Artist, track.Title, track.Duration, track.IsPlaying,
                    false, track.DurationKnown, track.AlbumTitle, track.IsBrowser);

                CompactEqualizer.IsPlaying = track.IsPlaying;

                string newTitle = string.IsNullOrWhiteSpace(track.Title) ? "Now Playing" : track.Title;
                string newArtist = string.IsNullOrWhiteSpace(track.Artist) ? "Audio" : track.Artist;
                if (ExpandedTitleText.Text != newTitle) { ExpandedTitleText.Text = newTitle; FadeInElement(ExpandedTitleText, 260, 0, 0); }
                if (ExpandedArtistText.Text != newArtist) { ExpandedArtistText.Text = newArtist; FadeInElement(ExpandedArtistText, 260, 0, 0); }

                if (track.Thumbnail != null)
                {
                    if (!ReferenceEquals(ExpandedAlbumImage.Source, track.Thumbnail)) FadeInElement(ExpandedAlbumImage, 300, 0, 0);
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
                UpdateCompactViewVisibility();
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
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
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
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                CycleTestPowerMode();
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
            _bluetoothAlertTimer.Stop();
            EndBluetoothAlert();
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
                     { MediaWifiStatusGlyph, ClockWifiStatusGlyph })
            {
                glyph.IsHotspot = state.IsHotspotActive;
                glyph.ToolTip = networkTooltip;
                glyph.Visibility = IsWifiActivityActive ? Visibility.Visible : Visibility.Collapsed;
            }

            UpdateCompactViewVisibility();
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
            ClockWifiStatusGlyph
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
        if (!_settingsService.Current.EnableBluetooth) return;

        App.Log($"OnBluetoothDeviceConnected: Name='{dev.Name}', Kind={dev.DeviceKind}, Battery={(dev.BatteryPercent is int b ? b + "%" : "not reported")}");

        _activeBluetoothDevice = dev;
        _isBluetoothAlertActive = true;
        _bluetoothAlertTimer.Stop();
        ClearTemporaryAlerts(keepBluetooth: true);

        // The card lives in the compact notch, so an open panel gives way to it.
        if (_isExpanded) CollapseDock();

        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);
        CompactBluetoothCard.Show(dev);

        UpdateCompactViewVisibility();
        CompactBluetoothCard.Opacity = 0.0;
        CompactBluetoothCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(160)));
        _bluetoothAlertTimer.Start();
    }

    private void EndBluetoothAlert()
    {
        _isBluetoothAlertActive = false;
        _activeBluetoothDevice = null;
        CompactBluetoothCard.BeginAnimation(OpacityProperty, null);
        CompactBluetoothCard.Opacity = 1.0;
        CompactBluetoothCard.Visibility = Visibility.Collapsed;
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

    #region Timer

    private void InitializeTimer()
    {
        _timerTick.Tick += (_, _) =>
        {
            _notchTimer.Tick();
            if (CompactTimerView.IsVisible) CompactTimerView.Refresh();
        };
        _timerAlarm.Tick += (_, _) =>
        {
            if (--_timerAlarmRepeats <= 0) _timerAlarm.Stop();
        };
        _timerSetupCloseTimer.Tick += (_, _) =>
        {
            _timerSetupCloseTimer.Stop();
            if (!IsPointerOverDock) CloseTimerSetup();
        };
        _notchTimer.Changed += OnTimerChanged;
        CompactTimerView.StartRequested += duration =>
        {
            _isTimerSetupOpen = false;
            _isTimerHovered = false;
            _notchTimer.Start(duration);
        };
        CompactTimerView.PauseRequested += _notchTimer.TogglePause;
        CompactTimerView.CancelRequested += () => { _pomodoroPhase = 0; _notchTimer.Cancel(); };
        CompactTimerView.PomodoroRequested += StartPomodoro;
        CompactTimerView.AddMinuteRequested += _notchTimer.AddMinute;
        CompactTimerView.MusicRequested += () => ExpandDock(IslandCategory.MediaPlayback, fromHover: true);
    }

    /// <summary>0 none, 1 focus (25 min), 2 break (5 min). A focus period is followed by its break automatically.</summary>
    private int _pomodoroPhase;

    private void StartPomodoro()
    {
        _isTimerSetupOpen = false;
        _isTimerHovered = false;
        _pomodoroPhase = 1;
        _notchTimer.Start(TimeSpan.FromMinutes(25));
    }

    private void OnTimerChanged()
    {
        if (_notchTimer.State == TimerState.Running) _timerTick.Start();
        else _timerTick.Stop();

        if (_notchTimer.State == TimerState.Finished && _pomodoroPhase == 1)
        {
            _pomodoroPhase = 2;
            _notchTimer.Start(TimeSpan.FromMinutes(5));
            return;
        }
        if (_notchTimer.State == TimerState.Finished && _pomodoroPhase == 2) _pomodoroPhase = 0;

        if (_notchTimer.State == TimerState.Finished)
        {
            _isTimerSetupOpen = false;
            _timerAlarmRepeats = 4;
            _timerAlarm.Start();
            ClearTemporaryAlerts();
            if (_isExpanded) CollapseDock();
            ShowDockSmooth();
            WindowHelper.EnsureTopMost(this);
        }
        else _timerAlarm.Stop();

        UpdateCompactViewVisibility();
    }

    private void ToggleTimerSetup()
    {
        // With a timer already counting, the notch shows it instead.
        if (_notchTimer.IsActive)
        {
            if (_isExpanded) CollapseDock();
            SetTimerHover(true);
            return;
        }
        if (_isTimerSetupOpen)
        {
            CloseTimerSetup();
            return;
        }
        if (_isExpanded) CollapseDock();
        _isTimerSetupOpen = true;
        ShowDockSmooth();
        UpdateCompactViewVisibility();
    }

    private void CloseTimerSetup()
    {
        _timerSetupCloseTimer.Stop();
        if (!_isTimerSetupOpen) return;
        _isTimerSetupOpen = false;
        UpdateCompactViewVisibility();
    }

    private void SetTimerHover(bool hovered)
    {
        if (!_notchTimer.IsActive) hovered = false;
        if (_isTimerHovered == hovered) return;
        _isTimerHovered = hovered;
        if (_isExpanded || CompactTimerView.Visibility != Visibility.Visible) return;
        ShowTimerPanel();
        AnimateCompactActivityState();
    }

    private void ShowTimerPanel()
    {
        var panel = _isTimerSetupOpen ? TimerPanel.Setup
            : _notchTimer.State == TimerState.Finished ? TimerPanel.Finished
            : _isTimerHovered ? TimerPanel.Expanded
            : TimerPanel.Compact;
        CompactTimerView.Show(_notchTimer, panel, IsMusicActive);
    }

    private void IdleTimerButton_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ToggleTimerSetup();
    }

    #endregion

    #region Downloads and uploads

    private void OnTransfersChanged()
    {
        IReadOnlyList<BackgroundTransfer> list = _settingsService.Current.EnableTransfers
            // Whole-PC download traffic during playback is most likely the video itself.
            ? _transferWatcher.Current.Where(t => !(t.IsNetworkOnly && t.Direction == TransferDirection.Download && IsMusicPlaying)).ToList()
            : [];
        if (_settingsService.Current.EnableFileCopyProgress) list = list.Concat(_copyWatcher.Current).ToList();
        bool keysChanged = !list.Select(t => t.Key).SequenceEqual(_transferList.Select(t => t.Key));
        _transferList = list;
        UpdateProcessDropdown();

        if (_isExpanded)
        {
            if (_activeCategory == IslandCategory.BackgroundTransfers)
            {
                // The last transfer finished and the monitor is off: nothing is left to show here.
                if (list.Count == 0 && !_settingsService.Current.ShowSystemMonitor)
                {
                    if (_settingsService.Current.EnableWeatherAndClock) SwitchCategory(IslandCategory.IdleClockWeather);
                    else CollapseDock();
                    return;
                }
                ViewTransfers.ShowExpanded(list, _systemStats);
                if (keysChanged) ResizeExpandedDock();
            }
            return;
        }

        if (keysChanged)
        {
            UpdateCompactViewVisibility();
        }
        else if (list.Count > 0 && CompactTransferView.Visibility == Visibility.Visible)
        {
            CompactTransferView.ShowCompact(list[0]);
            AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
        }
    }

    private void OnSystemStatsChanged()
    {
        _systemStats = _systemMonitor.Current;
        ViewTransfers.UpdateStats(_systemStats);
    }

    /// <summary>The clock card's dropdown is always there; its tip names what is running.</summary>
    private void UpdateProcessDropdown()
    {
        bool monitor = _settingsService?.Current.ShowSystemMonitor ?? true;
        IdleProcessDropdown.Visibility = monitor || HasTransfers ? Visibility.Visible : Visibility.Collapsed;
        IdleProcessDropdown.ToolTip = !HasTransfers ? "System monitor"
            : _transferList.Count == 1 ? _transferList[0].Name
            : $"{_transferList.Count} background transfers";
    }

    /// <summary>Applies the monitor and temperature toggles to the open process view.</summary>
    private void ApplyMonitorSettings(IslandSettings settings)
    {
        ViewTransfers.ConfigureMonitor(settings.ShowSystemMonitor, settings.ShowCpuTemperature);
        UpdateProcessDropdown();
        if (_isExpanded && _activeCategory == IslandCategory.BackgroundTransfers)
        {
            if (!settings.ShowSystemMonitor && _transferList.Count == 0)
            {
                if (settings.EnableWeatherAndClock) SwitchCategory(IslandCategory.IdleClockWeather);
                else CollapseDock();
                return;
            }
            ViewTransfers.ShowExpanded(_transferList, _systemStats);
            ResizeExpandedDock();
        }
    }

    private void IdleProcessDropdown_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SwitchCategory(IslandCategory.BackgroundTransfers);
    }

    #endregion

    #region Running activities

    private IReadOnlyList<NotchActivity> _lastActivities = [];

    /// <summary>Everything the notch is doing right now, most important first.</summary>
    private IReadOnlyList<NotchActivity> CurrentActivities()
    {
        var list = new List<NotchActivity>();
        if (_ringingCall != null)
            list.Add(new NotchActivity(NotchActivity.Call, 100, _ringingCall.Title, $"Incoming call · {_ringingCall.AppName}",
                Color.FromRgb(0x30, 0xD1, 0x58)));
        if (_notchTimer.State == TimerState.Finished)
            list.Add(new NotchActivity(NotchActivity.Timer, 90, "Time's up", "Timer finished", Color.FromRgb(0xFF, 0x9F, 0x0A)));
        if (_isNotificationAlertActive && _currentNotification != null)
            list.Add(new NotchActivity(NotchActivity.Notification, 70, _currentNotification.DisplayTitle,
                _currentNotification.AppName, Color.FromRgb(0x0A, 0x84, 0xFF)));
        if (_notchTimer.State is TimerState.Running or TimerState.Paused)
            list.Add(new NotchActivity(NotchActivity.Timer, 60, $"Timer {NotchTimer.Format(_notchTimer.Remaining)}",
                _notchTimer.State == TimerState.Paused ? "Paused" : "Running", Color.FromRgb(0xFF, 0x9F, 0x0A)));
        if (HasUpcomingEvent && _calendar.Current is { } upcoming)
            list.Add(new NotchActivity(NotchActivity.Calendar, 55, upcoming.Title,
                $"In {Math.Max(0, Math.Ceiling((upcoming.Start - DateTime.Now).TotalMinutes))} min", Color.FromRgb(0x64, 0xD2, 0xFF)));
        if (HasTransfers)
        {
            var lead = _transferList[0];
            string title = _transferList.Count > 1 ? $"{_transferList.Count} transfers" : lead.Name;
            string detail = lead.IsDone ? "Done"
                : lead.Direction == TransferDirection.Copy ? string.Join(" · ", new[] { lead.Speed, lead.TimeLeft }.Where(s => s != null))
                : lead.Progress is { } p ? $"{Math.Floor(p * 100):0}% · {TransferView.FormatSpeed(lead.BytesPerSecond)}"
                : TransferView.FormatSpeed(lead.BytesPerSecond);
            list.Add(new NotchActivity(NotchActivity.Transfer, 45, title, detail,
                lead.Direction == TransferDirection.Upload ? Color.FromRgb(0xBF, 0x5A, 0xF2) : Color.FromRgb(0x0A, 0x84, 0xFF)));
        }
        if (_isBluetoothAlertActive && _activeBluetoothDevice is { } bt)
            list.Add(new NotchActivity(NotchActivity.Bluetooth, 80, bt.Name,
                bt.BatteryPercent is int pct ? $"Connected \u00B7 {pct}%" : "Connected", Color.FromRgb(0x0A, 0x84, 0xFF)));
        if (IsMusicActive && _mediaManager?.CurrentTrack is { } track)
            list.Add(new NotchActivity(NotchActivity.Media, 50,
                string.IsNullOrWhiteSpace(track.Title) ? "Music" : track.Title,
                string.IsNullOrWhiteSpace(track.Artist) ? "Playing" : track.Artist, Color.FromRgb(0xFF, 0x37, 0x5F)));
        return list.OrderByDescending(a => a.Priority).ToList();
    }

    /// <summary>One dot for each activity beyond the one on show, up to three.</summary>
    private void UpdateActivityDots()
    {
        _lastActivities = CurrentActivities();
        int others = Math.Max(0, _lastActivities.Count - 1);
        bool show = others > 0 && !_isExpanded && CompactView.Visibility == Visibility.Visible;
        ActivityDots.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;

        ActivityDots.Children.Clear();
        foreach (var activity in _lastActivities.Skip(1).Take(3))
        {
            ActivityDots.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 5, Height = 5, Margin = new Thickness(0, 1.5, 0, 1.5),
                Fill = new SolidColorBrush(activity.Accent)
            });
        }
    }

    private void ActivityDots_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _showActivityList = !_showActivityList;
        if (_showActivityList) _activityListTimer?.Start();
        else _activityListTimer?.Stop();
        UpdateCompactViewVisibility();
    }

    private void OnActivityChosen(string key)
    {
        _showActivityList = false;
        _activityListTimer?.Stop();
        switch (key)
        {
            case NotchActivity.Call:
                break; // the call card is already on screen
            case NotchActivity.Recording:
                break; // the indicator is already on screen
            case NotchActivity.Bluetooth:
                break; // the connection card is already on screen
            case NotchActivity.Timer:
                SetTimerHover(true);
                break;
            case NotchActivity.Notification:
                ExpandDock(IslandCategory.AppNotification, fromHover: false);
                break;
            case NotchActivity.Media:
                ExpandDock(IslandCategory.MediaPlayback, fromHover: false);
                break;
            case NotchActivity.Calendar:
                OpenUpcomingEvent();
                break;
            case NotchActivity.Transfer:
                ExpandDock(IslandCategory.BackgroundTransfers, fromHover: false);
                break;
        }
        UpdateCompactViewVisibility();
    }

    #endregion

    #region Incoming calls

    private IslandNotification? _ringingCall;
    private bool _callBusy;

    private void ShowRingingCall(IslandNotification call)
    {
        _ringingCall = call;
        _showActivityList = false;
        if (_isExpanded) CollapseDock();
        CompactCallView.Show(call, AcceptLabelFor(call), "Decline");
        ShowDockSmooth();
        WindowHelper.EnsureTopMost(this);
        UpdateCompactViewVisibility();
    }

    /// <summary>The call ends when Windows removes its notification (answered, declined or missed).</summary>
    private void SyncRingingCall()
    {
        if (_ringingCall == null || _callBusy) return;
        var current = _notificationService.ActiveNotifications.FirstOrDefault(n => n.Id == _ringingCall.Id);
        if (current == null || !current.IsRinging)
        {
            _ringingCall = null;
            UpdateCompactViewVisibility();
            return;
        }
        if (!ReferenceEquals(current, _ringingCall))
        {
            _ringingCall = current;
            CompactCallView.Show(current, AcceptLabelFor(current), "Decline");
        }
    }

    private static void OpenPhoneLink()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\Microsoft.YourPhone_8wekyb3d8bbwe!App") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            App.Log($"Couldn't open Phone Link: {ex.Message}");
        }
    }

    private static string AcceptLabelFor(IslandNotification call) =>
        call.ActionLabels.FirstOrDefault(l => l.StartsWith("Accept", StringComparison.OrdinalIgnoreCase)) ?? "Accept";

    private async void OnCallAction(bool accept)
    {
        if (_ringingCall is not { } call || _callBusy) return;
        _callBusy = true;
        CompactCallView.SetBusy(true);
        CompactCallView.SetStatus(accept ? "Accepting…" : "Declining…");

        // Phone Link names the buttons "Accept on PC" and "Decline"; the others are fallbacks.
        string[] labels = accept
            ? new[] { AcceptLabelFor(call), "Accept on PC", "Accept", "Answer" }.Distinct().ToArray()
            : new[] { "Decline", "Hang up", "Reject" };
        var (pressed, _) = await Task.Run(() => ToastAutomation.Press(call.AppName, call.Title, labels));
        _callBusy = false;

        if (!pressed)
        {
            // Phone Link calls are not listed in Notification Center while they ring, so their
            // buttons cannot be reached. Phone Link itself takes the call, so open it there.
            if (call.AppName.Contains("Phone", StringComparison.OrdinalIgnoreCase))
            {
                OpenPhoneLink();
                CompactCallView.SetBusy(false);
                CompactCallView.SetStatus(accept ? "Answer in Phone Link" : "Decline in Phone Link");
                App.Log($"Opened Phone Link for the call from '{call.Title}' (buttons not reachable)");
                return;
            }
            CompactCallView.SetBusy(false);
            CompactCallView.SetStatus("Couldn't press that. Answer in the app.");
            return;
        }
        CompactCallView.SetStatus(accept ? "Accepted ✓" : "Declined");
        await Task.Delay(900);
        if (_ringingCall?.Id == call.Id)
        {
            // Windows normally removes the call's notification; the card should not outlive it.
            _ringingCall = null;
            UpdateCompactViewVisibility();
        }
    }

    #endregion

    #region Calendar events

    private void OnCalendarChanged()
    {
        if (!_isExpanded && HasUpcomingEvent) ShowDockSmooth();
        if (!HasUpcomingEvent) _isEventHovered = false;
        UpdateCompactViewVisibility();
    }

    private void SetEventHover(bool hovered, bool animate = true)
    {
        _eventHoverExitTimer.Stop();
        if (!HasUpcomingEvent) hovered = false;
        if (_isEventHovered == hovered) return;
        _isEventHovered = hovered;
        if (_isExpanded || CompactCalendarView.Visibility != Visibility.Visible) return;
        CompactCalendarView.Show(_calendar.Current!, hovered);
        if (animate) AnimateCompactActivityState();
    }

    private void OpenUpcomingEvent()
    {
        string target = _calendar.Current?.JoinUri is { Length: > 0 } link ? link : "outlookcal:";
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-outlook:calendar") { UseShellExecute = true }); }
            catch (Exception ex) { App.Log($"Couldn't open calendar: {ex.Message}"); }
        }
    }

    private void AnimateCompactActivityState()
    {
        if (_isExpanded) return;
        CompactView.Height = CurrentCompactHeight;
        AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
    }

    #endregion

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

    /// <summary>Position, duration and the bar that shows how far through the track playback is.</summary>
    private void UpdateMediaProgress()
    {
        if (ViewMediaPlayback.Visibility != Visibility.Visible || _mediaManager?.CurrentTrack is not { } track) return;
        TimeSpan duration = track.Duration > TimeSpan.Zero ? track.Duration : TimeSpan.FromSeconds(1);
        TimeSpan position = _mediaManager.GetLivePosition();
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (position > duration) position = duration;
        double fraction = position / duration;

        ExpandedProgressDone.Width = new GridLength(Math.Max(0.0001, fraction), GridUnitType.Star);
        ExpandedProgressLeft.Width = new GridLength(Math.Max(0.0001, 1 - fraction), GridUnitType.Star);
        ExpandedElapsedText.Text = FormatMediaTime(position);
        ExpandedRemainingText.Text = "-" + FormatMediaTime(duration - position);
    }

    private static string FormatMediaTime(TimeSpan time)
    {
        int total = (int)Math.Max(0, time.TotalSeconds);
        int hours = total / 3600, minutes = total / 60 % 60, seconds = total % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes}:{seconds:00}";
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

    private void OnNotificationReceived(IslandNotification notif)
    {
        if (!_settingsService.Current.EnableNotifications)
        {
            return;
        }

        _calendar.CaptureReminder($"{notif.AppName} {notif.AppId}", notif.Title, notif.Message);

        if (notif.IsRinging)
        {
            ShowRingingCall(notif);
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

    private bool IsRecordingShown => _recording.Active && (_settingsService?.Current.EnableRecordingIndicator ?? true);

    /// <summary>A song: the notch shows it. Videos and other media keep the notch clear behind a play button.</summary>
    private bool IsSongPlaying => IsMusicActive && _mediaManager?.CurrentTrack is { } t && !LyricsService.IsVideoTitle(t.Title) && !LyricsService.IsVideoTitle(t.Artist);

    private bool IsOtherMediaActive => IsMusicActive && !IsSongPlaying;

    private void ExpandedActivityDropdown_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _clickOpened = true;
        _expandedByHover = false;
        // A panel opened by a click stays a little longer after the pointer leaves, then closes on its own.
        _autoCollapseTimer.Stop();
        _autoCollapseTimer.Interval = TimeSpan.FromSeconds(2.5);
        SwitchCategory(IslandCategory.BackgroundTransfers);
    }
    private void ExpandedMediaPlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isExpanded) SwitchCategory(IslandCategory.MediaPlayback);
        else ExpandDock(IslandCategory.MediaPlayback, fromHover: false);
    }

    private void OnRecordingChanged()
    {
        _recording = _recordingWatcher.Current;
        // Pause and Stop are offered only for the Sound Recorder; a screen recording has no buttons here.
        bool allowActions = _recording.SoundRecorder && !_recording.Screen;
        CompactRecordingView.SetAllowActions(allowActions);
        ExpandedRecordingControls.SetAllowActions(allowActions);
        if (!_recording.Active)
        {
            CompactRecordingView.HideActions();
            ExpandedRecordingControls.HideActions();
        }
        SyncRecordingControls();
        // Hidden from captures while the microphone is in use or a known recorder runs; screenshots of idle screens still show it.
        WindowHelper.SetExcludedFromCapture(this, _recording.Active);
        UpdateCompactViewVisibility();
    }

    /// <summary>The blinking dot with Pause and Stop sits in the expanded notch while a recording runs.</summary>
    /// <summary>The play button in the expanded clock view opens the media pop-out for other media.</summary>
    private void SyncMediaPlayButtons()
    {
        ExpandedActivityDropdown.Visibility = _isExpanded && _activeCategory == IslandCategory.MediaPlayback ? Visibility.Visible : Visibility.Collapsed;
        ExpandedMediaPlayButton.Visibility = _isExpanded && _activeCategory == IslandCategory.IdleClockWeather && IsOtherMediaActive
            ? Visibility.Visible : Visibility.Hidden;
    }

    private void SyncRecordingControls()
    {
        SyncMediaPlayButtons();
        bool show = _isExpanded && _recording.Active && (_settingsService?.Current.EnableRecordingIndicator ?? true);
        if (!show) ExpandedRecordingControls.HideActions();
        ExpandedRecordingControls.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnNotificationsChanged()
    {
        Dispatcher.Invoke(() =>
        {
            if (!_settingsService.Current.EnableNotifications) return;
            SyncRingingCall();
            if (!_isNotificationAlertActive)
            {
                _currentNotification = null;
            }
            else
            {
                _currentNotification = _notificationService.ActiveNotifications.LastOrDefault(n => !n.IsRinging);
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
        });
    }

    private void UpdateCompactViewVisibility()
    {
        SyncRecordingControls();
        if (!HasUpcomingEvent) _isEventHovered = false;
        if (!_notchTimer.IsActive) _isTimerHovered = false;

        CompactView.Height = CurrentCompactHeight;

        if (_isExpanded)
        {
            SetWifiActivityAnimation(false);
            CompactView.Visibility = Visibility.Collapsed;
            return;
        }

        if (_isDragActive || _isDropFeedbackActive || _dragDropFeedbackTimer.IsEnabled)
        {
            SetWifiActivityAnimation(false);
            CompactView.Visibility = Visibility.Collapsed;
            ExpandedContainer.Visibility = Visibility.Collapsed;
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

        // Apply the next view directly. Taking a still-active view out of the
        // visual tree during a background refresh drops hover and mouse capture.
        FrameworkElement? nextView = true switch
        {
            _ when _ringingCall != null => CompactCallView,
            _ when _showActivityList => CompactActivityList,
            _ when IsTimerUrgent => CompactTimerView,
            _ when _isUnlockAlertActive => CompactUnlockView,
            _ when _isSilentRingAlertActive => CompactSilentRingView,
            _ when _isChargingAlertActive => CompactChargingView,
            _ when _isPowerModeAlertActive => CompactPowerModeView,
            _ when _isDndAlertActive => CompactDndView,
            _ when _isNightModeAlertActive => CompactNightModeView,
            _ when _isBluetoothAlertActive => CompactBluetoothCard,
            _ when _isWifiAlertActive && IsWifiActivityActive => CompactWifiView,
            _ when _isNotificationAlertActive && _currentNotification != null => CompactNotificationView,
            _ when IsRecordingShown => CompactRecordingView,
            _ when IsSplitActive => SplitLeadingMediaView,
            _ when ShowsTimer => CompactTimerView,
            _ when HasUpcomingEvent => CompactCalendarView,
            _ when IsSongPlaying => CompactMediaView,
            _ when IsOtherMediaActive => CompactMediaPlayButton,
            _ when _clipboardFeedbackTimer.IsEnabled => CompactClipboardFeedback,
            _ when HasTransfers => CompactTransferView,
            _ when _shelfItems.Count > 0 && _settingsService.Current.EnableDragDropClipboard => CompactShelfView,
            _ => null
        };

        if (nextView == CompactShelfView)
        {
            CompactShelfCountText.Text = _shelfItems.Count == 1 ? "1 held" : $"{_shelfItems.Count} held";
        }

        if (nextView == CompactTimerView) ShowTimerPanel();
        if (nextView == CompactRecordingView) CompactRecordingView.Show(_recording);
        if (nextView == CompactTransferView) CompactTransferView.ShowCompact(_transferList[0]);
        UpdateActivityDots();
        if (nextView == CompactActivityList) CompactActivityList.Show(_lastActivities);

        if (nextView == CompactCalendarView)
            CompactCalendarView.Show(_calendar.Current!, _isEventHovered);

        foreach (UIElement view in CompactView.Children)
        {
            Visibility visibility = view == nextView ? Visibility.Visible : Visibility.Collapsed;
            if (view.Visibility == visibility) continue;
            view.Visibility = visibility;
            if (visibility == Visibility.Visible && view is FrameworkElement shown) Motion.Reveal(shown);
        }

        SetWifiActivityAnimation(_isWifiAlertActive && IsWifiActivityActive);
        UpdateNightModePillVisibility();

        if (!_isExpanded)
        {
            if (!_isExpanded)
            {
                AnimateIsland(CurrentCompactWidth, CurrentCompactHeight);
            }
        }
    }

    private bool _isNotificationReplying;
    private bool _notificationBusy;
    private uint _notificationUiId;

    private void UpdateNotificationUI(IslandNotification notif)
    {
        if (_notificationUiId != notif.Id)
        {
            // A different notification: drop any half-written reply and the last result.
            _notificationUiId = notif.Id;
            ResetNotificationReply();
        }

        NotificationAppText.Text = notif.AppName;
        NotificationTitleText.Text = notif.DisplayTitle;
        NotificationSubtext.Text = string.IsNullOrWhiteSpace(notif.Message) ? "Notification" : notif.Message;
        NotificationTimeText.Text = "now";
        CompactNotifCountText.Text = Math.Max(1, _notificationService.Count).ToString();
        RenderNotificationActions(notif);

        CompactNotifIcon.SetNotification(notif);
        ExpandedNotifIcon.SetNotification(notif);
        NotificationContentScroller.ScrollToTop();
        if (_isExpanded && _activeCategory == IslandCategory.AppNotification)
            ResizeExpandedDock();
    }

    /// <summary>Reply is offered where it is known to work, or for chat apps until a try shows otherwise.</summary>
    private static bool CanReply(IslandNotification notif) => notif.SupportsReply ?? notif.IsMessagingApp;

    private System.Windows.Controls.Button MakeNotificationChip(string label, RoutedEventHandler click, bool primary = false)
    {
        var chip = new System.Windows.Controls.Button { Content = label, Style = (Style)ViewAppNotification.Resources["NotifChip"] };
        if (primary)
        {
            chip.SetResourceReference(BackgroundProperty, "AccentColorBrush");
            chip.Foreground = Brushes.White;
        }
        chip.Click += click;
        return chip;
    }

    private void RenderNotificationActions(IslandNotification notif)
    {
        NotificationActionsPanel.Children.Clear();
        NotificationActionsPanel.Visibility = _isNotificationReplying ? Visibility.Collapsed : Visibility.Visible;
        if (_isNotificationReplying) return;

        bool reply = CanReply(notif);
        if (reply) NotificationActionsPanel.Children.Add(MakeNotificationChip("Reply", NotificationReply_Click, primary: true));

        // The notification's own buttons, other than the one the reply box already covers.
        foreach (string label in notif.ActionLabels)
        {
            if (reply && System.Text.RegularExpressions.Regex.IsMatch(label, @"^\s*(reply|send)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
            var chip = MakeNotificationChip(label, NotificationAction_Click);
            chip.Tag = label;
            NotificationActionsPanel.Children.Add(chip);
        }

        if (!string.IsNullOrWhiteSpace(notif.AppUserModelId))
            NotificationActionsPanel.Children.Add(MakeNotificationChip("Open", NotificationOpen_Click));
        NotificationActionsPanel.Children.Add(MakeNotificationChip("Dismiss", NotificationDismiss_Click));
    }

    private void OnNotificationActionsDiscovered(IslandNotification notif)
    {
        if (_currentNotification?.Id != notif.Id || _notificationBusy) return;
        RenderNotificationActions(notif);
        if (_isExpanded && _activeCategory == IslandCategory.AppNotification) ResizeExpandedDock();
    }

    private void ShowNotificationStatus(string? text, string color = "#8CFFFFFF")
    {
        NotificationStatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        NotificationStatusText.Text = text ?? "";
        NotificationStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }

    private void ResetNotificationReply()
    {
        _isNotificationReplying = false;
        _notificationBusy = false;
        NotificationReplyBar.Visibility = Visibility.Collapsed;
        NotificationReplyBox.Text = "";
        NotificationReplyBox.IsEnabled = true;
        NotificationSendButton.IsEnabled = true;
        ShowNotificationStatus(null);
        WindowHelper.SetActivationEnabled(this, false);
    }

    private void EndNotificationAlert(bool dismissFromWindows)
    {
        _notificationAlertTimer.Stop();
        _isNotificationAlertActive = false;
        if (_currentNotification != null)
        {
            if (dismissFromWindows) _notificationService.Dismiss(_currentNotification.Id);
            _currentNotification = null;
        }
        ResetNotificationReply();

        // If this card was showing, fall back to whatever else is live.
        if (_activeCategory == IslandCategory.AppNotification) _activeCategory = IslandCategory.MediaPlayback;

        if (_isExpanded) CollapseDock();
        else UpdateCompactViewVisibility();
    }

    private void NotificationReply_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_currentNotification is not { } notif) return;
        _notificationAlertTimer.Stop();
        _isNotificationReplying = true;
        ShowNotificationStatus(null);
        NotificationReplyHint.Text = string.IsNullOrWhiteSpace(notif.ReplyHint) ? $"Reply to {notif.DisplayTitle}" : notif.ReplyHint;
        NotificationReplyBar.Visibility = Visibility.Visible;
        RenderNotificationActions(notif);
        ResizeExpandedDock();

        // Typing needs the window to take keyboard focus, which it normally refuses.
        WindowHelper.SetActivationEnabled(this, true);
        Activate();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            NotificationReplyBox.Focus();
            Keyboard.Focus(NotificationReplyBox);
        });
    }

    private void NotificationReplyBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        WindowHelper.SetActivationEnabled(this, true);
        Activate();
    }

    private void NotificationReplyBox_TextChanged(object sender, TextChangedEventArgs e) =>
        NotificationReplyHint.Visibility = NotificationReplyBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void NotificationReplyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            NotificationSend_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelNotificationReply();
        }
    }

    private void CancelNotificationReply()
    {
        if (_notificationBusy) return;
        _isNotificationReplying = false;
        NotificationReplyBar.Visibility = Visibility.Collapsed;
        NotificationReplyBox.Text = "";
        WindowHelper.SetActivationEnabled(this, false);
        if (_currentNotification != null) RenderNotificationActions(_currentNotification);
        ResizeExpandedDock();
        _notificationAlertTimer.Stop();
        _notificationAlertTimer.Start();
    }

    private async void NotificationSend_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        string text = NotificationReplyBox.Text.Trim();
        if (_notificationBusy || text.Length == 0 || _currentNotification is not { } notif) return;

        _notificationBusy = true;
        NotificationReplyBox.IsEnabled = NotificationSendButton.IsEnabled = false;
        ShowNotificationStatus("Sending\u2026");
        ResizeExpandedDock();

        var (result, _) = await Task.Run(() => ToastAutomation.Reply(notif.AppName, notif.Title, text));
        _notificationBusy = false;
        NotificationReplyBox.IsEnabled = NotificationSendButton.IsEnabled = true;

        switch (result)
        {
            case ToastReplyResult.Sent:
                ShowNotificationStatus("Sent \u2713", "#30D158");
                NotificationReplyBar.Visibility = Visibility.Collapsed;
                _notificationBusy = true; // keeps the card open for a moment
                await Task.Delay(1100);
                _notificationBusy = false;
                if (_currentNotification?.Id == notif.Id) EndNotificationAlert(dismissFromWindows: true);
                return;
            case ToastReplyResult.NoReplyBox:
                // Windows shows no reply box for this one, so stop offering it.
                notif.SupportsReply = false;
                _isNotificationReplying = false;
                NotificationReplyBar.Visibility = Visibility.Collapsed;
                WindowHelper.SetActivationEnabled(this, false);
                ShowNotificationStatus("This app doesn't allow quick replies. Open it to reply.", "#FF9F0A");
                RenderNotificationActions(notif);
                break;
            case ToastReplyResult.NotFound:
                ShowNotificationStatus("Couldn't reach this message in Windows to reply. Open the app to reply.", "#FF9F0A");
                break;
            default:
                ShowNotificationStatus("Couldn't send that. Try again, or open the app.", "#FF9F0A");
                break;
        }
        ResizeExpandedDock();
    }

    private async void NotificationAction_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_notificationBusy || sender is not System.Windows.Controls.Button { Tag: string label } || _currentNotification is not { } notif) return;

        _notificationBusy = true;
        ShowNotificationStatus("Working\u2026");
        ResizeExpandedDock();
        var (pressed, _) = await Task.Run(() => ToastAutomation.Press(notif.AppName, notif.Title, label));
        _notificationBusy = false;

        if (pressed)
        {
            ShowNotificationStatus($"{label} \u2713", "#30D158");
            _notificationBusy = true;
            await Task.Delay(900);
            _notificationBusy = false;
            if (_currentNotification?.Id == notif.Id) EndNotificationAlert(dismissFromWindows: true);
            return;
        }
        ShowNotificationStatus($"Couldn't press \u201c{label}\u201d. Open the app instead.", "#FF9F0A");
        ResizeExpandedDock();
    }

    private void NotificationOpen_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_currentNotification is not { } notif) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{notif.AppUserModelId}") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            App.Log($"Couldn't open {notif.AppName}: {ex.Message}");
        }
        EndNotificationAlert(dismissFromWindows: true);
    }

    private void NotificationDismiss_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        EndNotificationAlert(dismissFromWindows: true);
    }

    #region Live Lyrics / Captions

    private void OnLyricsAvailabilityChanged(bool hasLyrics)
    {
        Dispatcher.Invoke(() =>
        {
            ExpandedLyricsButton.Visibility = hasLyrics ? Visibility.Visible : Visibility.Collapsed;
            bool stripWasVisible = ExpandedLyricStrip.Visibility == Visibility.Visible;
            ExpandedLyricStrip.Visibility = hasLyrics ? Visibility.Visible : Visibility.Collapsed;
            if (!hasLyrics) ResetInlineLyrics();
            if (stripWasVisible != hasLyrics && _isExpanded && _activeCategory == IslandCategory.MediaPlayback)
                ResizeExpandedDock();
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

    /// <summary>Eases an element in: a fade from <paramref name="fromOpacity"/>, and an optional rise from below.</summary>
    private static void FadeInElement(FrameworkElement element, int milliseconds, double fromOpacity, double riseFrom)
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        element.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(fromOpacity, 1, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = ease
        });
        if (riseFrom != 0)
        {
            if (element.RenderTransform is not System.Windows.Media.TranslateTransform)
                element.RenderTransform = new System.Windows.Media.TranslateTransform();
            element.RenderTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(riseFrom, 0, TimeSpan.FromMilliseconds(milliseconds))
                {
                    EasingFunction = ease
                });
        }
    }

    private bool _inlineLyricsAActive = true;
    private string _inlineLyricCurrent = string.Empty;
    private string _inlineLyricNext = string.Empty;

    /// <summary>
    /// The music card's two lines roll together: the old pair lifts and fades while the new pair rises into place.
    /// A line that comes back after a skip back rolls the other way.
    /// </summary>
    private void RollInlineLyrics(string current, string next, int newIdx, int oldIdx)
    {
        if (current == _inlineLyricCurrent && next == _inlineLyricNext) return;
        bool first = string.IsNullOrEmpty(_inlineLyricCurrent);
        _inlineLyricCurrent = current;
        _inlineLyricNext = next;

        var inPanel = _inlineLyricsAActive ? InlineLyricsB : InlineLyricsA;
        var outPanel = _inlineLyricsAActive ? InlineLyricsA : InlineLyricsB;
        var inTrans = _inlineLyricsAActive ? InlineLyricsBTrans : InlineLyricsATrans;
        var outTrans = _inlineLyricsAActive ? InlineLyricsATrans : InlineLyricsBTrans;
        var inCurrent = _inlineLyricsAActive ? InlineLyricCurrentB : ExpandedLyricCurrent;
        var inNext = _inlineLyricsAActive ? InlineLyricNextB : ExpandedLyricNext;

        inCurrent.Text = current;
        inNext.Text = next;

        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(first ? 160 : 210);
        double direction = newIdx >= oldIdx ? 1 : -1;
        double lift = first ? 0 : 10;

        inPanel.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        inTrans.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(direction * lift, 0, duration) { EasingFunction = ease });
        outPanel.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, duration) { EasingFunction = ease });
        outTrans.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(-direction * lift, duration) { EasingFunction = ease });

        _inlineLyricsAActive = !_inlineLyricsAActive;
    }

    /// <summary>Clears both layers when a song has no lyrics, so the next song starts clean.</summary>
    private void ResetInlineLyrics()
    {
        _inlineLyricsAActive = true;
        _inlineLyricCurrent = string.Empty;
        _inlineLyricNext = string.Empty;
        ExpandedLyricCurrent.Text = string.Empty;
        ExpandedLyricNext.Text = string.Empty;
        InlineLyricCurrentB.Text = string.Empty;
        InlineLyricNextB.Text = string.Empty;
        InlineLyricsA.BeginAnimation(UIElement.OpacityProperty, null);
        InlineLyricsB.BeginAnimation(UIElement.OpacityProperty, null);
        InlineLyricsATrans.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        InlineLyricsBTrans.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
        InlineLyricsA.Opacity = 1;
        InlineLyricsB.Opacity = 0;
        InlineLyricsATrans.Y = 0;
        InlineLyricsBTrans.Y = 0;
    }
    private void OnLyricsActiveLineChanged(string prev, string curr, string next, string nextPlusOne, int newIdx, int oldIdx)
    {
        Dispatcher.Invoke(() =>
        {
            string cleanCurr = string.IsNullOrWhiteSpace(curr) ? "♪ Music ♪" : curr;
            // The music card shows the line being sung and the one after it.
            RollInlineLyrics(cleanCurr, string.IsNullOrWhiteSpace(next) ? "" : next, newIdx, oldIdx);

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

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && (Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            if (e.Key == Key.W)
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
        _notchSize.MoveTo(DragHoverWidth, DragHoverHeight);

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
        CompactView.Opacity = 0.0;
        ExpandedContainer.Opacity = 0.0;
        CompactView.Visibility = Visibility.Collapsed;
        ExpandedContainer.Visibility = Visibility.Collapsed;
        DragDropFeedbackOverlay.Visibility = Visibility.Visible;
        DragDropFeedbackOverlay.Opacity = 1.0;
        _notchSize.MoveTo(DragHoverWidth, DragHoverHeight);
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
