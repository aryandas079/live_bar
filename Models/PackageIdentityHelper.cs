using System.Runtime.InteropServices;

namespace WindowsLive.Models;

/// <summary>Detects whether the current process is executing with MSIX package identity.</summary>
public static class PackageIdentityHelper
{
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);

    public static bool IsPackaged { get; } = DetectIsPackaged();

    private static bool DetectIsPackaged()
    {
        try
        {
            uint length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            return result == 0 || result == ErrorInsufficientBuffer;
        }
        catch
        {
            return false;
        }
    }
}
