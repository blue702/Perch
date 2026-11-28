using System.Runtime.InteropServices;
using System.Windows;

namespace Perch.Services;

internal readonly record struct TaskbarRects(Rect Taskbar, Rect Tray);

/// <summary>
/// Finds the real Windows taskbar and notification-area rectangles in physical
/// pixels. The strip is positioned next to the tray instead of trying to inject
/// a child window into Explorer's XAML taskbar (which Windows 11 no longer supports).
/// </summary>
internal static class TaskbarLocator
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowExW(
        IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    public static IntPtr FindTaskbar()
    {
        return FindWindowW("Shell_TrayWnd", null);
    }

    public static bool TryGetRects(out TaskbarRects rects)
    {
        rects = default;
        var taskbar = FindTaskbar();
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar))
        {
            return false;
        }

        if (!GetWindowRect(taskbar, out var taskbarRect) ||
            taskbarRect.Right <= taskbarRect.Left ||
            taskbarRect.Bottom <= taskbarRect.Top)
        {
            return false;
        }

        var taskbarBounds = new Rect(
            taskbarRect.Left, taskbarRect.Top,
            taskbarRect.Right - taskbarRect.Left,
            taskbarRect.Bottom - taskbarRect.Top);

        var tray = FindWindowExW(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray == IntPtr.Zero)
        {
            tray = FindWindowExW(taskbar, IntPtr.Zero, "TrayInputIndicatorWnd", null);
        }

        Rect trayBounds;
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var trayRect) &&
            trayRect.Right > trayRect.Left)
        {
            trayBounds = new Rect(
                trayRect.Left, trayRect.Top,
                trayRect.Right - trayRect.Left,
                trayRect.Bottom - trayRect.Top);
        }
        else
        {
            // Extremely defensive fallback: reserve the rightmost 18% of the taskbar.
            var estimatedWidth = Math.Min(taskbarBounds.Width * 0.18, 360);
            trayBounds = new Rect(
                taskbarBounds.Right - estimatedWidth,
                taskbarBounds.Top,
                estimatedWidth,
                taskbarBounds.Height);
        }

        rects = new TaskbarRects(taskbarBounds, trayBounds);
        return true;
    }
}
