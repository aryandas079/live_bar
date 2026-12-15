using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>
/// The card shown for a few seconds when a Bluetooth device connects: its name, its type,
/// and its battery when Windows reports one.
/// </summary>
public partial class BluetoothBatteryCard : UserControl
{
    private static readonly Brush GoodBrush = Freeze(Color.FromRgb(0x30, 0xD1, 0x58));
    private static readonly Brush LowBrush = Freeze(Color.FromRgb(0xFF, 0x9F, 0x0A));
    private static readonly Brush CriticalBrush = Freeze(Color.FromRgb(0xFF, 0x45, 0x3A));

    private const double BatteryFillMaxWidth = 16.0;

    public BluetoothBatteryCard()
    {
        InitializeComponent();
    }

    /// <summary>Shows a newly connected device.</summary>
    public void Show(BluetoothDeviceInfo device)
    {
        NameText.Text = device.Name;
        DeviceGlyph.Text = device.DeviceKind switch
        {
            BluetoothDeviceKind.Smartphone => "",   // CellPhone
            BluetoothDeviceKind.AudioHeadset => "", // Headphone
            _ => ""                                 // Bluetooth
        };
        SetBattery(device.BatteryPercent);
    }

    /// <summary>Sets the battery level, or hides it when there is none.</summary>
    public void SetBattery(int? percent)
    {
        if (percent is not int value)
        {
            BatteryPanel.Visibility = Visibility.Collapsed;
            return;
        }

        int clamped = Math.Clamp(value, 0, 100);
        Brush fill = clamped <= 10 ? CriticalBrush : clamped <= 20 ? LowBrush : GoodBrush;

        PercentText.Text = $"{clamped}%";
        PercentText.Foreground = fill;
        BatteryFill.Background = fill;
        BatteryFill.Width = Math.Max(2.5, clamped / 100.0 * BatteryFillMaxWidth);
        BatteryPanel.Visibility = Visibility.Visible;
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
