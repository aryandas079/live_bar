using System.Windows.Media;

namespace WindowsLive.Models;

/// <summary>One thing the notch is doing right now: a call, a timer, a notification, music or an event.</summary>
public sealed record NotchActivity(string Key, int Priority, string Title, string Subtitle, Color Accent)
{
    public const string Call = "call";
    public const string Bluetooth = "bluetooth";
    public const string Recording = "recording";
    public const string Timer = "timer";
    public const string Notification = "notification";
    public const string Calendar = "calendar";
    public const string Media = "media";
    public const string Transfer = "transfer";
}
