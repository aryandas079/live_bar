using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace WindowsLive.Controls;

/// <summary>
/// The in-call indicator: four bars that move while a call holds the microphone. The animation runs only while
/// the view is shown, so the notch does no animation work when there is no call.
/// </summary>
public partial class InCallView : UserControl
{
    public InCallView()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the hang-up button is pressed.</summary>
    public event System.Action? HangUpRequested;

    /// <summary>Names the app in the tooltip so it is clear which call the button ends.</summary>
    public void SetApp(string? app)
    {
        ToolTip = string.IsNullOrEmpty(app) ? null : $"{app} call";
    }

    private void HangUp_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        HangUpRequested?.Invoke();
    }

    private void InCallView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var wave = (Storyboard)Resources["Wave"];
        if (IsVisible) wave.Begin(this, true);
        else wave.Stop(this);
    }
}