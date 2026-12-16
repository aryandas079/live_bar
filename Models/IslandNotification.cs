using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media.Imaging;

namespace WindowsLive.Models;

public enum KnownNotificationApp
{
    Generic,
    Instagram,
    TwitterX,
    Facebook,
    WhatsApp,
    Telegram,
    Discord,
    Slack,
    YouTube,
    System,
    Mail,
    Spotify,
    AppleMusic
}

public class IslandNotification
{
    public uint Id { get; set; }
    public string AppName { get; set; } = "Notification";
    public string AppId { get; set; } = "";
    /// <summary>Identifies the app to Windows; used to open it.</summary>
    public string AppUserModelId { get; set; } = "";
    /// <summary>The notification's own buttons, when they could be read from its pop-up.</summary>
    public IReadOnlyList<string> ActionLabels { get; set; } = [];
    /// <summary>True or false once known from the pop-up or an attempt; null while unknown.</summary>
    public bool? SupportsReply { get; set; }
    public string? ReplyHint { get; set; }

    /// <summary>
    /// A call that is ringing now, from any app. Recognised by its wording, or by the Accept and
    /// Decline buttons on its toast. Missed, ended and declined calls are not ringing.
    /// </summary>
    public bool IsRinging
    {
        get
        {
            string text = $"{Title} {Message}".ToLowerInvariant();
            if (text.Contains("missed") || text.Contains("ended") || text.Contains("declined") ||
                text.Contains("no answer") || text.Contains("voicemail") || text.Contains("call back"))
                return false;

            bool worded = text.Contains("incoming call") || text.Contains("incoming voice call") ||
                          text.Contains("incoming video call") || text.Contains("incoming audio call") ||
                          text.Contains("is calling") || text.Contains("calling you") || text.Contains("ringing") ||
                          text.Contains("calling") || text.Contains("call from") ||
                          text.Contains("voice call") || text.Contains("video call") ||
                          text.Contains("video chat") || text.Contains("audio call");
            bool buttons = ActionLabels.Any(l => l.StartsWith("Accept", StringComparison.OrdinalIgnoreCase)) &&
                           ActionLabels.Any(l => l.StartsWith("Decline", StringComparison.OrdinalIgnoreCase) ||
                                                 l.StartsWith("Reject", StringComparison.OrdinalIgnoreCase));
            return worded || buttons;
        }
    }
    /// <summary>A Clock app alarm that is ringing (its title is "Alarm").</summary>
    public bool IsAlarm =>
        Title.Trim().Equals("Alarm", StringComparison.OrdinalIgnoreCase) &&
        (AppName.Contains("Clock", StringComparison.OrdinalIgnoreCase) || AppName.Contains("Alarm", StringComparison.OrdinalIgnoreCase));

    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public BitmapImage? AppLogo { get; set; }
    public DateTime ReceivedTime { get; set; } = DateTime.Now;

    public KnownNotificationApp AppType => ResolveAppType();

    public bool IsMessagingApp =>
        AppType == KnownNotificationApp.WhatsApp ||
        AppType == KnownNotificationApp.Telegram ||
        AppType == KnownNotificationApp.Discord ||
        AppType == KnownNotificationApp.Slack ||
        AppType == KnownNotificationApp.Instagram ||
        AppType == KnownNotificationApp.TwitterX ||
        AppType == KnownNotificationApp.Facebook ||
        AppName.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Telegram", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Signal", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Discord", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Slack", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Messenger", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Teams", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Messages", StringComparison.OrdinalIgnoreCase) ||
        AppName.Contains("Chat", StringComparison.OrdinalIgnoreCase);

    public string DisplayTitle
    {
        get
        {
            switch (AppType)
            {
                case KnownNotificationApp.Instagram:
                    if (IsBrowserOrGeneric(AppName)) return "Instagram";
                    break;
                case KnownNotificationApp.TwitterX:
                    if (IsBrowserOrGeneric(AppName)) return "Twitter";
                    break;
                case KnownNotificationApp.Facebook:
                    if (IsBrowserOrGeneric(AppName)) return "Facebook";
                    break;
                case KnownNotificationApp.WhatsApp:
                    if (IsBrowserOrGeneric(AppName)) return "WhatsApp";
                    break;
                case KnownNotificationApp.Telegram:
                    if (IsBrowserOrGeneric(AppName)) return "Telegram";
                    break;
                case KnownNotificationApp.Discord:
                    if (IsBrowserOrGeneric(AppName)) return "Discord";
                    break;
                case KnownNotificationApp.YouTube:
                    if (IsBrowserOrGeneric(AppName)) return "YouTube";
                    break;
                case KnownNotificationApp.System:
                    return "System";
            }

            string cleanTitle = WindowsLive.Services.UwpResourceResolver.Clean(Title, AppName);
            if (!string.IsNullOrWhiteSpace(cleanTitle) && !IsBrowserOrGeneric(cleanTitle))
            {
                return cleanTitle;
            }

            return !string.IsNullOrWhiteSpace(AppName) ? WindowsLive.Services.UwpResourceResolver.Clean(AppName, "Notification") : "Notification";
        }
    }

    private static bool IsBrowserOrGeneric(string str)
    {
        return str.Contains("Edge", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("Chrome", StringComparison.OrdinalIgnoreCase) ||
               str.Contains("Browser", StringComparison.OrdinalIgnoreCase) ||
               str.Equals("Notification", StringComparison.OrdinalIgnoreCase);
    }

    private KnownNotificationApp ResolveAppType()
    {
        string combined = $"{AppName} {AppId} {Title} {Message}".ToLowerInvariant();

        if (combined.Contains("instagram"))
            return KnownNotificationApp.Instagram;

        if (combined.Contains("twitter") || combined.Contains("x.com") || combined.Contains("tweet") ||
            AppName.Equals("X", StringComparison.OrdinalIgnoreCase) || Title.Equals("X", StringComparison.OrdinalIgnoreCase))
            return KnownNotificationApp.TwitterX;

        if (combined.Contains("whatsapp") || combined.Contains("wa.me"))
            return KnownNotificationApp.WhatsApp;

        if (combined.Contains("telegram") || combined.Contains("t.me"))
            return KnownNotificationApp.Telegram;

        if (combined.Contains("facebook") || combined.Contains("messenger") || combined.Contains("fb.com"))
            return KnownNotificationApp.Facebook;

        if (combined.Contains("discord"))
            return KnownNotificationApp.Discord;

        if (combined.Contains("slack"))
            return KnownNotificationApp.Slack;

        if (combined.Contains("youtube"))
            return KnownNotificationApp.YouTube;

        if (combined.Contains("outlook") || combined.Contains("mail") || combined.Contains("gmail"))
            return KnownNotificationApp.Mail;

        if (combined.Contains("spotify"))
            return KnownNotificationApp.Spotify;

        if (combined.Contains("apple music") || AppId.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase))
            return KnownNotificationApp.AppleMusic;

        if (combined.Contains("windows") || combined.Contains("system") || combined.Contains("settings") ||
            combined.Contains("security") || combined.Contains("battery") || combined.Contains("bluetooth") ||
            AppId.Contains("ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
            AppId.Contains("immersivecontrolcenter", StringComparison.OrdinalIgnoreCase) ||
            AppId.Contains("Microsoft.Windows", StringComparison.OrdinalIgnoreCase))
            return KnownNotificationApp.System;

        return KnownNotificationApp.Generic;
    }
}
