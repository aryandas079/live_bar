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
        string caller = string.IsNullOrWhiteSpace(call.Title) ? call.AppName : call.Title.Trim();
        bool changed = _shownFor != $"{call.Id}|{caller}";
        _shownFor = $"{call.Id}|{caller}";

        CallerText.Text = caller;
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
