param()
$ErrorActionPreference = 'Stop'

# Run against the open LiveBar – Dynamic Desktop window, then restore its original position and size.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class CustomizerSizeChecks
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MinMaxInfo
    {
        public Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }
    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, ref MinMaxInfo info);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr window, int command);
}
'@

[void][CustomizerSizeChecks]::SetProcessDpiAwarenessContext([IntPtr](-4))
$process = Get-Process -Name WindowsLive.WinUI3 -ErrorAction SilentlyContinue |
    Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
$window = if ($process) { $process.MainWindowHandle } else { [IntPtr]::Zero }
if ($window -eq [IntPtr]::Zero) { throw 'Open LiveBar – Dynamic Desktop before running this check.' }

$wasMinimized = [CustomizerSizeChecks]::IsIconic($window)
$wasMaximized = [CustomizerSizeChecks]::IsZoomed($window)
[void][CustomizerSizeChecks]::ShowWindow($window, 9)
$original = [CustomizerSizeChecks+Rect]::new()
[void][CustomizerSizeChecks]::GetWindowRect($window, [ref]$original)
$scale = [Math]::Max(96, [CustomizerSizeChecks]::GetDpiForWindow($window)) / 96.0
$minimumWidth = [int][Math]::Ceiling(800 * $scale)
$minimumHeight = [int][Math]::Ceiling(600 * $scale)

try {
    $info = [CustomizerSizeChecks+MinMaxInfo]::new()
    [void][CustomizerSizeChecks]::SendMessage($window, 0x0024, [IntPtr]::Zero, [ref]$info)
    if ($info.MinTrackSize.X -lt $minimumWidth -or $info.MinTrackSize.Y -lt $minimumHeight) {
        throw "Windows resize tracking has no effective minimum: $($info.MinTrackSize.X) x $($info.MinTrackSize.Y)."
    }
    Write-Output "PASS resize tracking minimum $($info.MinTrackSize.X) x $($info.MinTrackSize.Y)"

    foreach ($size in @(@(0, 0), @(1, 1), @(($minimumWidth + 100), 1), @(1, ($minimumHeight + 100)))) {
        if (![CustomizerSizeChecks]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, $size[0], $size[1], 0x0016)) {
            throw 'Windows rejected the resize request.'
        }
        $deadline = [DateTime]::UtcNow.AddSeconds(3)
        do {
            Start-Sleep -Milliseconds 50
            $rect = [CustomizerSizeChecks+Rect]::new()
            [void][CustomizerSizeChecks]::GetWindowRect($window, [ref]$rect)
            $width = $rect.Right - $rect.Left
            $height = $rect.Bottom - $rect.Top
        } while (($width -lt $minimumWidth -or $height -lt $minimumHeight) -and [DateTime]::UtcNow -lt $deadline)
        if ($width -lt $minimumWidth -or $height -lt $minimumHeight) {
            throw "Resize to $($size[0]) x $($size[1]) bypassed minimum: actual $width x $height."
        }
        Write-Output "PASS requested $($size[0]) x $($size[1]), actual $width x $height"
    }

    [void][CustomizerSizeChecks]::ShowWindow($window, 6)
    Start-Sleep -Milliseconds 150
    if (![CustomizerSizeChecks]::IsIconic($window)) { throw 'Minimizing no longer works.' }
    [void][CustomizerSizeChecks]::ShowWindow($window, 9)
    Write-Output 'PASS minimize and restore'
}
finally {
    [void][CustomizerSizeChecks]::ShowWindow($window, 9)
    [void][CustomizerSizeChecks]::SetWindowPos($window, [IntPtr]::Zero, $original.Left, $original.Top,
        ($original.Right - $original.Left), ($original.Bottom - $original.Top), 0x0014)
    if ($wasMaximized) { [void][CustomizerSizeChecks]::ShowWindow($window, 3) }
    if ($wasMinimized) { [void][CustomizerSizeChecks]::ShowWindow($window, 6) }
}
