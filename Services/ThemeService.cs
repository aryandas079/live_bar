using System;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsLive.Services;

public class ThemeService
{
    public event Action? ThemeChanged;

    public bool IsDarkTheme { get; private set; } = true;
    public string NotchThemeMode { get; private set; } = "Dark";
    public bool TransparencyEnabled { get; private set; } = true;
    public Color AccentColor { get; private set; }
    public SolidColorBrush AccentBrush { get; private set; } = new(Colors.DodgerBlue);

    // Dynamic surfaces
    public SolidColorBrush SurfaceDarkBrush { get; private set; } = new(Color.FromArgb(128, 10, 10, 11));
    public SolidColorBrush SurfaceBorderBrush { get; private set; } = new(Color.FromArgb(43, 255, 255, 255));
    public SolidColorBrush SubtleHoverBrush { get; private set; } = new(Color.FromArgb(31, 255, 255, 255));
    public SolidColorBrush TextPrimaryBrush { get; private set; } = new(Color.FromArgb(242, 255, 255, 255));
    public SolidColorBrush TextSecondaryBrush { get; private set; } = new(Color.FromArgb(140, 255, 255, 255));
    public SolidColorBrush CardBackgroundBrush { get; private set; } = new(Color.FromArgb(120, 24, 24, 26));
    public SolidColorBrush PlayButtonBackgroundBrush { get; private set; } = new(Colors.White);
    public SolidColorBrush PlayButtonForegroundBrush { get; private set; } = new(Colors.Black);
    public SolidColorBrush CircleButtonBackgroundBrush { get; private set; } = new(Color.FromArgb(40, 255, 255, 255));

    public ThemeService()
    {
        App.Log("ThemeService constructor started");
        UpdateTheme();
        App.Log("ThemeService initial UpdateTheme completed");
        SystemEvents.UserPreferenceChanged += (s, e) =>
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                UpdateTheme();
            }
        };
    }

    public void SetNotchTheme(string? mode)
    {
        string normalized = mode switch
        {
            "Light" => "Light",
            "SystemTint" => "SystemTint",
            "Translucent" => "Translucent",
            _ => "Dark"
        };
        if (NotchThemeMode == normalized) return;
        NotchThemeMode = normalized;
        UpdateTheme();
    }

    public void UpdateTheme()
    {
        App.Log($"ThemeService.UpdateTheme started (Mode={NotchThemeMode})");
        // 1. Check Light vs Dark theme and Transparency settings
        bool isLight = false;
        bool transparency = true;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key != null)
            {
                var val = key.GetValue("AppsUseLightTheme");
                if (val is int intVal)
                {
                    isLight = intVal == 1;
                }

                var transVal = key.GetValue("EnableTransparency");
                if (transVal is int intTrans)
                {
                    transparency = intTrans == 1;
                }
            }
        }
        catch { }

        TransparencyEnabled = transparency;

        // 2. Fetch system accent color directly from Windows Registry
        Color accent = Color.FromRgb(0, 120, 215); // Fallback Windows Blue
        try
        {
            using var dwmKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (dwmKey != null)
            {
                var col = dwmKey.GetValue("AccentColor") ?? dwmKey.GetValue("ColorizationColor");
                if (col is int abgr)
                {
                    byte a = 255;
                    byte r = (byte)(abgr & 0xFF);
                    byte g = (byte)((abgr >> 8) & 0xFF);
                    byte b = (byte)((abgr >> 16) & 0xFF);
                    accent = Color.FromArgb(a, r, g, b);
                }
            }
        }
        catch (Exception ex)
        {
            App.Log($"ThemeService: registry accent read failed: {ex.Message}");
        }

        AccentColor = accent;
        AccentBrush = new SolidColorBrush(AccentColor);
        AccentBrush.Freeze();

        // 3. Apply selected Notch Theme palette
        if (NotchThemeMode == "Light")
        {
            IsDarkTheme = false;
            ApplyLightPalette(Color.FromRgb(245, 245, 247), Color.FromArgb(50, 0, 0, 0), Color.FromRgb(230, 230, 236));
        }
        else if (NotchThemeMode == "SystemTint")
        {
            if (isLight)
            {
                IsDarkTheme = false;
                var surface = BlendColors(Color.FromRgb(244, 245, 248), accent, 0.16);
                var card = BlendColors(Color.FromRgb(229, 231, 238), accent, 0.20);
                var border = Color.FromArgb(95, accent.R, accent.G, accent.B);
                ApplyLightPalette(surface, border, card);
            }
            else
            {
                IsDarkTheme = true;
                var surface = BlendColors(Color.FromRgb(10, 10, 14), accent, 0.22);
                var card = BlendColors(Color.FromRgb(22, 22, 28), accent, 0.26);
                var border = Color.FromArgb(110, accent.R, accent.G, accent.B);
                ApplyDarkPalette(surface, border, card);
            }
        }
        else if (NotchThemeMode == "Translucent")
        {
            IsDarkTheme = true;
            ApplyDarkPalette(
                Color.FromArgb(168, 13, 14, 18),
                Color.FromArgb(88, 255, 255, 255),
                Color.FromArgb(88, 32, 34, 42));
        }
        else
        {
            // Dark (default OLED solid dark)
            IsDarkTheme = true;
            ApplyDarkPalette(
                Color.FromRgb(10, 10, 12),
                Color.FromArgb(48, 255, 255, 255),
                Color.FromRgb(24, 24, 28));
        }

        SurfaceDarkBrush.Freeze();
        SurfaceBorderBrush.Freeze();
        SubtleHoverBrush.Freeze();
        TextPrimaryBrush.Freeze();
        TextSecondaryBrush.Freeze();
        CardBackgroundBrush.Freeze();
        PlayButtonBackgroundBrush.Freeze();
        PlayButtonForegroundBrush.Freeze();
        CircleButtonBackgroundBrush.Freeze();

        App.Log("ThemeService.UpdateTheme finished successfully");
        ThemeChanged?.Invoke();
    }

    private void ApplyDarkPalette(Color surface, Color border, Color card)
    {
        SurfaceDarkBrush = new SolidColorBrush(surface);
        SurfaceBorderBrush = new SolidColorBrush(border);
        SubtleHoverBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
        TextPrimaryBrush = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        TextSecondaryBrush = new SolidColorBrush(Color.FromArgb(168, 255, 255, 255));
        CardBackgroundBrush = new SolidColorBrush(card);
        PlayButtonBackgroundBrush = new SolidColorBrush(Colors.White);
        PlayButtonForegroundBrush = new SolidColorBrush(Color.FromRgb(10, 10, 12));
        CircleButtonBackgroundBrush = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255));
    }

    private void ApplyLightPalette(Color surface, Color border, Color card)
    {
        SurfaceDarkBrush = new SolidColorBrush(surface);
        SurfaceBorderBrush = new SolidColorBrush(border);
        SubtleHoverBrush = new SolidColorBrush(Color.FromArgb(25, 0, 0, 0));
        TextPrimaryBrush = new SolidColorBrush(Color.FromRgb(20, 20, 24));
        TextSecondaryBrush = new SolidColorBrush(Color.FromRgb(95, 95, 105));
        CardBackgroundBrush = new SolidColorBrush(card);
        PlayButtonBackgroundBrush = new SolidColorBrush(Color.FromRgb(20, 20, 24));
        PlayButtonForegroundBrush = new SolidColorBrush(Colors.White);
        CircleButtonBackgroundBrush = new SolidColorBrush(Color.FromArgb(25, 0, 0, 0));
    }

    private static Color BlendColors(Color baseColor, Color tintColor, double tintRatio)
    {
        double baseRatio = 1.0 - tintRatio;
        return Color.FromRgb(
            (byte)Math.Clamp(baseColor.R * baseRatio + tintColor.R * tintRatio, 0, 255),
            (byte)Math.Clamp(baseColor.G * baseRatio + tintColor.G * tintRatio, 0, 255),
            (byte)Math.Clamp(baseColor.B * baseRatio + tintColor.B * tintRatio, 0, 255));
    }
}
