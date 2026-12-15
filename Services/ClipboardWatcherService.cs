using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace WindowsLive.Services;

public class ClipboardWatcherService
{
    public event Action<string>? ClipboardTextChanged;
    private readonly DispatcherTimer _pollTimer;
    private string _lastText = string.Empty;
    private uint _lastSequence;

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
    public string LastCopiedText => _lastText;

    public ClipboardWatcherService()
    {
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _pollTimer.Tick += OnTick;
        _pollTimer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // Opening the clipboard can block the UI thread for a second when another app holds it
        // (or the session is locked), so only read it after Windows reports a change.
        uint sequence = GetClipboardSequenceNumber();
        if (sequence == _lastSequence) return;
        _lastSequence = sequence;

        try
        {
            if (Clipboard.ContainsText())
            {
                string text = Clipboard.GetText().Trim();
                if (!string.IsNullOrEmpty(text) && text != _lastText)
                {
                    _lastText = text;
                    ClipboardTextChanged?.Invoke(_lastText);
                }
            }
        }
        catch { }
    }
}
