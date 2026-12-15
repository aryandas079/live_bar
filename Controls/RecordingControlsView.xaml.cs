using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowsLive.Services;

namespace WindowsLive.Controls;

/// <summary>
/// The blinking dot in the corner of the expanded notch. A click shows Pause and Stop for the recording.
/// </summary>
public partial class RecordingControlsView : UserControl
{
    public event Action? PauseRequested;
    public event Action? StopRequested;
    /// <summary>Raised when Pause and Stop open or close, so the notch can resize around them.</summary>
    public event Action? ActionsToggled;

    public bool IsActionsOpen => Actions.Visibility == Visibility.Visible;

    /// <summary>False during a screen recording: the buttons would not reach it, so they are not offered.</summary>
    public bool AllowActions { get; private set; } = true;

    public void SetAllowActions(bool allow)
    {
        AllowActions = allow;
        if (!allow) HideActions();
    }

    /// <summary>Shows the dot for the current state.</summary>
    public void Show(RecordingState state) => Dot.Show(state);

    public RecordingControlsView()
    {
        InitializeComponent();
    }

    /// <summary>Hides the buttons again, for example when the notch closes.</summary>
    public void HideActions()
    {
        if (!IsActionsOpen) return;
        Actions.Visibility = Visibility.Collapsed;
        ActionsToggled?.Invoke();
    }

    private void Dot_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!AllowActions) return;
        Actions.Visibility = IsActionsOpen ? Visibility.Collapsed : Visibility.Visible;
        ActionsToggled?.Invoke();
    }

    private void Pause_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        PauseRequested?.Invoke();
    }

    private void Stop_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Actions.Visibility = Visibility.Collapsed;
        ActionsToggled?.Invoke();
        StopRequested?.Invoke();
    }
}