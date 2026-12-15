using System;
using System.Linq;
using System.Windows.Automation;

namespace WindowsLive.Services;

/// <summary>
/// Pauses or stops a recording in the Windows Sound Recorder (Voice Recorder), by pressing its own buttons.
/// The app saves what it has recorded on stop, so this does not discard the file. Other recorders are not
/// reachable this way, so nothing happens for them.
/// </summary>
public static class RecordingActions
{
    private static readonly string[] WindowTitles = { "Sound Recorder", "Voice Recorder" };

    /// <summary>True while the Sound Recorder window is recording (it shows a Stop recording button).</summary>
    public static bool SoundRecordingInProgress()
    {
        try
        {
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                string title = window.Current.Name ?? string.Empty;
                if (!WindowTitles.Any(t => title.Equals(t, StringComparison.OrdinalIgnoreCase))) continue;
                var stop = window.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, "Stop recording"));
                if (stop != null) return true;
            }
        }
        catch (Exception ex)
        {
            App.Log($"RecordingActions state: {ex.Message}");
        }
        return false;
    }

    public static bool Pause() => Press("Pause");

    public static bool Stop() => Press("Stop recording");

    private static bool Press(string buttonNameContains)
    {
        try
        {
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                string title = window.Current.Name ?? string.Empty;
                if (!WindowTitles.Any(t => title.Equals(t, StringComparison.OrdinalIgnoreCase))) continue;

                var buttons = window.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                foreach (AutomationElement button in buttons)
                {
                    string name = button.Current.Name ?? string.Empty;
                    if (name.Contains(buttonNameContains, StringComparison.OrdinalIgnoreCase) &&
                        button.TryGetCurrentPattern(InvokePattern.Pattern, out object pattern))
                    {
                        ((InvokePattern)pattern).Invoke();
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            App.Log($"RecordingActions: {ex.Message}");
        }
        return false;
    }
}