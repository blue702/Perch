using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Perch.Services;

/// <summary>
/// WPF menus in a non-activating window do not reliably receive the
/// deactivation/click-away that normally closes them. A low-level mouse hook
/// closes the menu on the next click outside its popup, even though the owner
/// window never becomes active.
/// </summary>
internal sealed class ContextMenuDismissal : IDisposable
{
    private const int WhMouseLl = 14;
    private const int WmLeftButtonDown = 0x0201;
    private const int WmRightButtonDown = 0x0204;
    private const int WmMiddleButtonDown = 0x0207;
    private const int WmXButtonDown = 0x020B;
    private const int WmXButton2Down = 0x020C;

    private readonly ContextMenu _menu;
    private readonly Dispatcher _dispatcher;
    private IntPtr _hook;
    private LowLevelMouseProc? _proc;
    private NativeRect _menuRect;
    private bool _disposed;

    public ContextMenuDismissal(ContextMenu menu)
    {
        _menu = menu;
        _dispatcher = menu.Dispatcher;
        _menu.Opened += OnOpened;
        _menu.Closed += OnClosed;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(Install, DispatcherPriority.Loaded);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Uninstall();
    }

    private void Install()
    {
        Uninstall();
        if (_disposed || !_menu.IsOpen)
        {
            return;
        }

        _menuRect = GetMenuRect();
        _proc ??= HookProc;
        _hook = SetWindowsHookEx(WhMouseLl, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            _hook = SetWindowsHookEx(WhMouseLl, _proc, IntPtr.Zero, 0);
        }
    }

    private void Uninstall()
    {
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private NativeRect GetMenuRect()
    {
        if (PresentationSource.FromVisual(_menu) is HwndSource source &&
            source.Handle != IntPtr.Zero &&
            GetWindowRect(source.Handle, out var rect))
        {
            return rect;
        }

        try
        {
            var origin = _menu.PointToScreen(new System.Windows.Point(0, 0));
            var end = _menu.PointToScreen(new System.Windows.Point(
                Math.Max(1, _menu.ActualWidth),
                Math.Max(1, _menu.ActualHeight)));
            return new NativeRect
            {
                Left = (int)origin.X,
                Top = (int)origin.Y,
                Right = (int)end.X,
                Bottom = (int)end.Y
            };
        }
        catch
        {
            return default;
        }
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _menu.IsOpen && IsButtonDown(wParam))
        {
            var info = Marshal.PtrToStructure<LowLevelMouseInfo>(lParam);
            if (_menuRect.Right > _menuRect.Left &&
                !PtInRect(ref _menuRect, info.Point))
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    if (!_disposed && _menu.IsOpen)
                    {
                        _menu.IsOpen = false;
                    }
                }));
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool IsButtonDown(IntPtr wParam)
    {
        var message = wParam.ToInt32();
        return message is WmLeftButtonDown or WmRightButtonDown or WmMiddleButtonDown
            or WmXButtonDown or WmXButton2Down;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Uninstall();
        _menu.Opened -= OnOpened;
        _menu.Closed -= OnClosed;
    }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LowLevelMouseInfo
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PtInRect(ref NativeRect rect, NativePoint point);
}
