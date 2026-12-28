using System.Runtime.InteropServices;

namespace RouterTray;

internal static class TrayWindowFrame
{
    private const int UseImmersiveDarkMode = 20;

    public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        int enabled = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, in enabled, sizeof(int));
    }

    public static void PositionAnchor(IntPtr hwnd, int x, int y)
    {
        // Bypass the WinForms minimum size for the two-pixel transparent anchor.
        _ = SetWindowPos(hwnd, 0, x, y, 2, 2, 0x14); // SWP_NOZORDER | SWP_NOACTIVATE
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, in int value, int size);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);
}
