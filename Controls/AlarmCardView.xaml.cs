using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowsLive.Controls;

/// <summary>A ringing alarm in the notch: its label and time, with Snooze and Stop.</summary>
public partial class AlarmCardView : UserControl
{
    public event Action? SnoozeRequested;
    public event Action? StopRequested;

    public AlarmCardView()
    {
        InitializeComponent();
    }

    /// <summary>Fills the card. The label is what the alarm was set to say; the time is when it rings.</summary>
    public void Show(string label, string time)
    {
        LabelText.Text = string.IsNullOrWhiteSpace(label) ? "Alarm" : label;
        TimeText.Text = time;
        SetStatus(null);
    }

    /// <summary>Shows a one-line result in place of the time, or hides it.</summary>
    public void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        TimeText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;
        SnoozeButton.IsEnabled = StopButton.IsEnabled = string.IsNullOrEmpty(text);
    }

    public void SetBusy(bool busy)
    {
        SnoozeButton.IsEnabled = StopButton.IsEnabled = !busy;
    }

    private void Snooze_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SnoozeRequested?.Invoke();
    }

    private void Stop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        StopRequested?.Invoke();
    }
}