using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsLive.Services;

/// <summary>Reads the title of the window in front, e.g. "Mastermind • Taylor Swift" for Spotify in a browser.</summary>
internal static class ForegroundWindowTitle
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    public static string Read()
    {
        try
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return string.Empty;
            var title = new StringBuilder(512);
            GetWindowText(window, title, title.Capacity);
            return title.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }
}