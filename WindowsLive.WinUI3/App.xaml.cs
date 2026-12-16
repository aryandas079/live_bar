using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Xaml;
using WindowsLive.Models;

namespace WindowsLive.WinUI3;

public partial class App : Application
{
    private const string MutexName = "WindowsLive.WinUI3.Customizer.SingleInstanceMutex";
    private const string WindowTitle = "LiveBar – Dynamic Desktop";

    private static Mutex? _singleInstanceMutex;
    private Window? _window;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public App()
    {
        InitializeComponent();

        UnhandledException += (_, args) =>
        {
            Log($"WinUI3 UnhandledException: {args.Exception}");
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log($"AppDomain UnhandledException: {args.ExceptionObject}");
        };
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(SharedSettingsStore.SettingsDirectory);
            string logPath = Path.Combine(SharedSettingsStore.SettingsDirectory, "customizer_debug.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            Log("LiveBar – Dynamic Desktop already running; bringing existing window to foreground.");
            IntPtr existingHwnd = FindWindow(null, WindowTitle);
            if (existingHwnd != IntPtr.Zero)
            {
                ShowWindow(existingHwnd, 9); // SW_RESTORE
                SetForegroundWindow(existingHwnd);
            }
            Exit();
            return;
        }

        Log("Launching LiveBar – Dynamic Desktop window.");
        try
        {
            _window = new MainWindow();
            Log("MainWindow constructed; calling Activate().");
            _window.Activate();
            Log("MainWindow.Activate() completed.");
        }
        catch (Exception ex)
        {
            Log($"OnLaunched exception: {ex}");
        }
    }
}
