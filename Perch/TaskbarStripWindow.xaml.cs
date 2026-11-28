using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Perch.Services;
using Perch.ViewModels;
using Point = System.Windows.Point;

namespace Perch;

/// <summary>
/// A compact always-visible readout that sits on the taskbar immediately to the
/// left of the notification area. It is a topmost borderless window rather than
/// a real Explorer deskband: Windows 11 no longer renders those.
/// </summary>
public partial class TaskbarStripWindow : Window, IDisposable
{
    private const int MonitorDefaultToNearest = 2;

    private readonly MainWindow _owner;
    private readonly DispatcherTimer _positionTimer;
    private readonly ContextMenu _menu;
    private readonly MenuItem _startupItem;
    private bool _disposed;

    internal TaskbarStripWindow(MainWindow owner, MainViewModel viewModel)
    {
        InitializeComponent();
        _owner = owner;
        DataContext = viewModel;

        _startupItem = new MenuItem
        {
            Header = "开机自动启动",
            IsCheckable = true
        };
        _startupItem.Click += (_, _) => _owner.SetAutoStartFromMenu(_startupItem.IsChecked);

        _menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
            HasDropShadow = true
        };
        _menu.Items.Add(CreateItem("打开面板", (_, _) => _owner.ShowPanel()));
        _menu.Items.Add(CreateItem("立即刷新", (_, _) => _owner.RefreshFromMenu()));
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(CreateItem("退出 Perch", (_, _) => _owner.ExitFromMenu()));
        _menu.Opened += (_, _) =>
        {
            _owner.OnStripMenuOpened();
            _startupItem.IsChecked = _owner.AutoStartEnabled;
        };
        _menu.Closed += (_, _) => _owner.OnStripMenuClosed();

        _positionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _positionTimer.Tick += (_, _) =>
        {
            if (_menu.IsOpen)
            {
                return;
            }

            UpdatePresence();
            if (IsVisible)
            {
                PositionOnTaskbar();
                EnsureTopmost();
            }
        };

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(handle, -20).ToInt64();
            // Stay out of the foreground so showing/positioning the strip never
            // deactivates the flyout. Mouse input still reaches the strip.
            SetWindowLongPtr(handle, -20, new IntPtr(style | 0x00000080 | 0x08000000));
        };
    }

    public void ShowStrip()
    {
        if (_disposed || IsVisible)
        {
            return;
        }

        Left = -10000;
        Top = -10000;
        Opacity = 0;
        Show();
        UpdateLayout();
        PositionOnTaskbar();
        EnsureTopmost();
        Opacity = 1;
        _positionTimer.Start();
    }

    public void RefreshAutoStart(bool enabled)
    {
        _startupItem.IsChecked = enabled;
    }

    private static MenuItem CreateItem(string header, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = header };
        item.Click += handler;
        return item;
    }

    private void PositionOnTaskbar()
    {
        if (!TaskbarLocator.TryGetRects(out var rects))
        {
            PositionFallback();
            return;
        }

        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformFromDevice;
        if (transform is null)
        {
            PositionFallback();
            return;
        }

        var taskbarTopLeft = transform.Value.Transform(new Point(rects.Taskbar.Left, rects.Taskbar.Top));
        var taskbarBottomRight = transform.Value.Transform(new Point(rects.Taskbar.Right, rects.Taskbar.Bottom));
        var trayTopLeft = transform.Value.Transform(new Point(rects.Tray.Left, rects.Tray.Top));

        var taskbarWidth = taskbarBottomRight.X - taskbarTopLeft.X;
        var taskbarHeight = taskbarBottomRight.Y - taskbarTopLeft.Y;
        if (taskbarWidth < taskbarHeight)
        {
            // Vertical taskbars are rare; use the floating fallback above the work area.
            PositionFallback();
            return;
        }

        var stripWidth = ActualWidth > 1 ? ActualWidth : Width;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        var left = trayTopLeft.X - stripWidth - 10;
        var top = taskbarTopLeft.Y + (taskbarHeight - stripHeight) / 2.0;
        left = Math.Max(taskbarTopLeft.X + 8, left);

        if (Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5)
        {
            Left = left;
            Top = top;
        }
    }

    private void PositionFallback()
    {
        var area = SystemParameters.WorkArea;
        var stripWidth = ActualWidth > 1 ? ActualWidth : Width;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        Left = area.Right - stripWidth - 12;
        Top = area.Bottom - stripHeight - 8;
    }

    /// <summary>
    /// Explorer's taskbar is also a topmost window. When it is activated it can
    /// be raised above our topmost strip, which makes the strip disappear behind
    /// the taskbar. Re-assert our z-order on a low-frequency timer.
    /// </summary>
    private void EnsureTopmost()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(
            handle, HwndTopmost, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    private void UpdatePresence()
    {
        if (_disposed || _menu.IsOpen)
        {
            return;
        }

        var fullscreen = IsFullscreenAppForeground();
        if (fullscreen)
        {
            if (IsVisible)
            {
                Hide();
            }
        }
        else if (!IsVisible)
        {
            Show();
            UpdateLayout();
            PositionOnTaskbar();
        }
    }

    private bool IsFullscreenAppForeground()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || !IsWindowVisible(foreground))
        {
            return false;
        }

        if (foreground == new WindowInteropHelper(this).Handle ||
            foreground == new WindowInteropHelper(_owner).Handle)
        {
            return false;
        }

        var className = new StringBuilder(256);
        if (GetClassNameW(foreground, className, className.Capacity) > 0)
        {
            var name = className.ToString();
            if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                return false;
            }
        }

        if (!GetWindowRect(foreground, out var windowRect))
        {
            return false;
        }

        var monitor = MonitorFromWindow(foreground, MonitorDefaultToNearest);
        var monitorInfo = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref monitorInfo))
        {
            return false;
        }

        const int tolerance = 2;
        var area = monitorInfo.Monitor;
        return windowRect.Left <= area.Left + tolerance &&
               windowRect.Top <= area.Top + tolerance &&
               windowRect.Right >= area.Right - tolerance &&
               windowRect.Bottom >= area.Bottom - tolerance;
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        e.Handled = true;
        _owner.ToggleFromStrip();
    }

    private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        e.Handled = true;
        _startupItem.IsChecked = _owner.AutoStartEnabled;
        _menu.PlacementTarget = StripRoot;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _positionTimer.Stop();
        if (_menu.IsOpen)
        {
            _menu.IsOpen = false;
        }

        Close();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr newValue);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int CbSize;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo monitorInfo);

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
