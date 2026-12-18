using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FocusTimer.Services;

public static class WindowInterop
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int VK_CONTROL = 0x11;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public static bool TryGetCursorScreenPos(out int x, out int y)
    {
        if (GetCursorPos(out NativePoint pt))
        {
            x = pt.X;
            y = pt.Y;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    public static bool IsCtrlPressed()
    {
        return (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
    }

    public static void SetClickThrough(Window window, bool clickThrough)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        int desired = clickThrough ? (exStyle | WS_EX_TRANSPARENT) : (exStyle & ~WS_EX_TRANSPARENT);
        if (desired != exStyle)
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, desired);
        }
    }
}
