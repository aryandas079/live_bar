using System;
using System.IO;
using System.Text.Json;

namespace WindowsLive.Models;

public class IslandSettings
{
    // Behavior
    public bool IsNotchAttachedMode { get; set; } = true; // true = Attached Notch, false = Floating Pill
    public bool HideInMaximizedOrFullScreen { get; set; } = true;
    public bool RevealOnWebcamHover { get; set; } = true;
    public double WebcamHoverHeight { get; set; } = 22.0;
    public bool AutoExpandOnHover { get; set; } = true;
    public bool LaunchOnStartup { get; set; } = true;

    // Appearance
    public string NotchTheme { get; set; } = "Dark"; // Dark, Light, SystemTint, Translucent
    public double CompactWidth { get; set; } = 160.0;
    public double CompactHeight { get; set; } = 36.0;
    public double CornerRadius { get; set; } = 16.0;
    public bool UseSystemAccent { get; set; } = true;
    public string CustomAccentHex { get; set; } = "#0078D7";
    public bool ShowShadow { get; set; } = true;

    // Modules
    public bool EnableTimer { get; set; } = true; // on for settings files saved before the timer existed
    public bool EnableTransfers { get; set; } = true; // downloads and uploads
    public bool EnableFileCopyProgress { get; set; } = true; // Explorer copy and move progress
    public bool EnableRecordingIndicator { get; set; } = true; // microphone and screen recording
    public bool ShowSystemMonitor { get; set; } = true; // CPU, GPU and memory page in the dropdown
    public bool ShowCpuTemperature { get; set; } = true; // temperature tile on that page
    public bool EnableMediaAndLyrics { get; set; }
    public bool EnableNotifications { get; set; }
    public bool EnableBatteryAndPower { get; set; }
    public bool EnableBluetooth { get; set; }
    public bool EnableWifi { get; set; }
    public bool EnableDragDropClipboard { get; set; }
    public bool EnableWeatherAndClock { get; set; }
    public bool EnableSystemStatus { get; set; }

    // Weather sync
    public string WeatherCity { get; set; } = "Silchar";
    public bool WeatherUseCelsius { get; set; } = true;
    public long WeatherRefreshRequest { get; set; }
}

public static class SharedSettingsStore
{
    public static string SettingsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".windowslive");

    public static string SettingsFilePath => Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static IslandSettings Load()
        => TryLoad(out var settings) ? settings : new IslandSettings();

    public static bool TryLoad(out IslandSettings settings)
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                using var stream = new FileStream(SettingsFilePath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                string json = reader.ReadToEnd();
                var loaded = JsonSerializer.Deserialize<IslandSettings>(json);
                if (loaded != null)
                {
                    settings = loaded;
                    return true;
                }
            }
        }
        catch { }
        settings = new IslandSettings();
        return false;
    }

    public static bool Save(IslandSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(settings, JsonOpts);
            // Readers must see a complete document, including while a slider is moving.
            string temporaryPath = SettingsFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, SettingsFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            return true;
        }
        catch { return false; }
    }
}
