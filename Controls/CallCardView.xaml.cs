using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WindowsLive.Models;

namespace WindowsLive.Controls;

/// <summary>An incoming call in the notch: the caller, where it comes from, and Accept or Decline.</summary>
public partial class CallCardView : UserControl
{
    private string? _shownFor;

    public event Action? AcceptRequested;
    public event Action? DeclineRequested;

    public CallCardView()
    {
        InitializeComponent();
        // The phone glyph rocks gently, as a ringing phone does.
        AcceptWiggle.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(1800),
            RepeatBehavior = RepeatBehavior.Forever,
            KeyFrames =
            {
                new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)),
                new SplineDoubleKeyFrame(-8, KeyTime.FromPercent(0.15), new KeySpline(0.4, 0, 0.6, 1)),
                new SplineDoubleKeyFrame(8, KeyTime.FromPercent(0.3), new KeySpline(0.4, 0, 0.6, 1)),
                new SplineDoubleKeyFrame(-8, KeyTime.FromPercent(0.45), new KeySpline(0.4, 0, 0.6, 1)),
                new SplineDoubleKeyFrame(0, KeyTime.FromPercent(0.6), new KeySpline(0.4, 0, 0.6, 1)),
                new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)),
            }
        });
    }

    /// <summary>Fills the card for a ringing call. Calling it again for the same call only refreshes the text.</summary>
    public void Show(IslandNotification call, string acceptLabel, string declineLabel)
    {
        string caller = CallerFor(call);
        bool changed = _shownFor != $"{call.Id}|{caller}";
        _shownFor = $"{call.Id}|{caller}";

        CallerText.Text = caller;
        // A call mirrored through Phone Link names the real app in its title (Messenger, Instagram...); that app is the badge.
        string source = SourceFor(call);
        var badgeImage = string.Equals(source, call.AppName, StringComparison.OrdinalIgnoreCase) ? call.AppLogo : null;
        AppBadge.Source = badgeImage;
        AppBadge.Visibility = badgeImage == null ? Visibility.Collapsed : Visibility.Visible;
        AppBadgeLetter.Text = string.IsNullOrEmpty(source) ? "" : source.Substring(0, 1).ToUpperInvariant();
        AppBadgeLetter.Visibility = badgeImage == null ? Visibility.Visible : Visibility.Collapsed;
        AppBadgeHost.Visibility = Visibility.Visible;
        Initials.Text = InitialsFor(caller);
        AcceptButton.ToolTip = acceptLabel;
        DeclineButton.ToolTip = declineLabel;
        AcceptButton.IsEnabled = DeclineButton.IsEnabled = true;
        StatusText.Visibility = Visibility.Collapsed;

        InvalidateMeasure();
        UpdateLayout();
        if (changed) Motion.Reveal(this, 0.9);
    }

    /// <summary>Shows a one-line result, such as "Accepting…", in place of the caller's line.</summary>
    public void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        AcceptButton.IsEnabled = DeclineButton.IsEnabled = string.IsNullOrEmpty(text);

    }

    public void SetBusy(bool busy) => AcceptButton.IsEnabled = DeclineButton.IsEnabled = !busy;

    private static readonly string[] SocialApps =
    {
        "Messenger", "Instagram", "Facebook", "WhatsApp", "Telegram", "Snapchat", "Signal", "Discord", "Viber",
        "WeChat", "LINE", "TikTok", "Skype", "Teams", "Slack", "Google Meet", "Meet", "Duo", "Phone Link"
    };

    // "Anna is calling you", "Incoming video call from Anna", "Calling from Anna"
    private static readonly Regex CallerPattern = new(
        @"(?:call(?:ing)? from|incoming (?:video |voice |audio )?(?:call|chat) from)\s+(?<n>[^•\n]+)|^(?<n>[^•\n]+?)\s+(?:is (?:video |voice |audio )?(?:calling|ringing)|wants to (?:call|video))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] CallWords = { "call", "calling", "incoming", "video", "voice", "audio", "ringing", "chat" };

    private static bool IsAppLabel(string text, IslandNotification call) =>
        text.Length == 0 ||
        text.Equals(call.AppName, StringComparison.OrdinalIgnoreCase) ||
        SocialApps.Any(a => text.Equals(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>The app the call really comes from: the title, when Phone Link or a browser is only relaying it.</summary>
    private static string SourceFor(IslandNotification call)
    {
        string title = call.Title.Trim();
        return !title.Equals(call.AppName, StringComparison.OrdinalIgnoreCase) &&
               SocialApps.Any(a => title.Equals(a, StringComparison.OrdinalIgnoreCase))
            ? title
            : call.AppName;
    }

    /// <summary>The caller's name. Relayed social calls carry the app in the title, so the name is read from the message.</summary>
    private static string CallerFor(IslandNotification call)
    {
        string title = call.Title.Trim();
        if (!IsAppLabel(title, call)) return title;

        string message = call.Message ?? "";
        var match = CallerPattern.Match(message);
        if (match.Success) return match.Groups["n"].Value.Trim();

        foreach (string part in message.Split('•', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length > 40 || IsAppLabel(part, call)) continue;
            if (CallWords.Any(w => part.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            return part;
        }
        return title.Length > 0 ? title : call.AppName;
    }

    private static string InitialsFor(string caller)
    {
        var letters = caller.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Any(char.IsLetter))
            .Take(2)
            .Select(word => char.ToUpperInvariant(word.First(char.IsLetter)))
            .ToArray();
        return letters.Length == 0 ? "#" : new string(letters);
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        AcceptRequested?.Invoke();
    }

    private void Decline_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        DeclineRequested?.Invoke();
    }
}
