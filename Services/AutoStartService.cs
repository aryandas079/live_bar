using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using WindowsLive.Models;

namespace WindowsLive.Services;

/// <summary>Registers the unpackaged notch itself for the current user's next sign-in.</summary>
public static class AutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public static Action<string>? Log { get; set; }
    public static string? LastError { get; private set; }

    public static bool EnsureAutoStartRegistered(string? executablePath = null)
    {
        if (PackageIdentityHelper.IsPackaged)
        {
            LastError = null;
            Log?.Invoke("AutoStartService: packaged under MSIX; startup is managed by Windows StartupTask.");
            return true;
        }

        try
        {
            string exe = Path.GetFullPath(executablePath ?? Path.Combine(AppContext.BaseDirectory, "WindowsLive.exe"));
            if (!File.Exists(exe)) throw new FileNotFoundException("The notch executable was not found.", exe);
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
            {
                key.SetValue("WindowsLive", $"\"{exe}\"", RegistryValueKind.String);
                key.DeleteValue("WindowsLiveDynamicIsland", false);
            }
            using (var key = Registry.CurrentUser.CreateSubKey(ApprovedPath, true))
            {
                key.SetValue("WindowsLive", new byte[] { 2,0,0,0,0,0,0,0,0,0,0,0 }, RegistryValueKind.Binary);
                key.DeleteValue("WindowsLiveDynamicIsland", false);
            }
            RemoveLegacyShortcuts();
            RemoveLegacyTasks();
            if (!IsRegistered(exe)) throw new IOException("Windows did not retain the startup registration.");
            LastError = null;
            Log?.Invoke($"AutoStartService: enabled startup for {exe}");
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; Log?.Invoke($"AutoStartService: {ex.Message}"); return false; }
    }

    public static bool DisableAutoStart()
    {
        if (PackageIdentityHelper.IsPackaged)
        {
            LastError = null;
            Log?.Invoke("AutoStartService: packaged under MSIX; startup is managed by Windows StartupTask.");
            return true;
        }

        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
            {
                key?.DeleteValue("WindowsLive", false);
                key?.DeleteValue("WindowsLiveDynamicIsland", false);
            }
            using (var key = Registry.CurrentUser.OpenSubKey(ApprovedPath, true))
            {
                key?.DeleteValue("WindowsLive", false);
                key?.DeleteValue("WindowsLiveDynamicIsland", false);
            }
            RemoveLegacyShortcuts();
            RemoveLegacyTasks();
            LastError = null;
            Log?.Invoke("AutoStartService: disabled startup");
            return true;
        }
        catch (Exception ex) { LastError = ex.Message; Log?.Invoke($"AutoStartService: {ex.Message}"); return false; }
    }

    public static bool IsRegistered(string executablePath)
    {
        if (PackageIdentityHelper.IsPackaged) return false;
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return string.Equals(key?.GetValue("WindowsLive") as string,
            $"\"{Path.GetFullPath(executablePath)}\"", StringComparison.OrdinalIgnoreCase);
    }

    private static void RemoveLegacyShortcuts()
    {
        string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        foreach (string name in new[] { "WindowsLive.lnk", "WindowsLiveDynamicIsland.lnk" })
        {
            string path = Path.Combine(startup, name);
            if (File.Exists(path)) File.Delete(path);
        }
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", true);
        key?.DeleteValue("WindowsLive.lnk", false);
        key?.DeleteValue("WindowsLiveDynamicIsland.lnk", false);
    }

    private static void RemoveLegacyTasks()
    {
        foreach (string name in new[] { "WindowsLive_AutoStart", "WindowsLiveDynamicIsland" })
        {
            var start = new ProcessStartInfo("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("/Delete"); start.ArgumentList.Add("/TN");
            start.ArgumentList.Add(name); start.ArgumentList.Add("/F");
            using var process = Process.Start(start);
            if (process != null && !process.WaitForExit(1500))
                throw new TimeoutException("Windows did not finish removing the old startup task.");
        }
    }
}
