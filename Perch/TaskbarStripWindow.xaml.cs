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
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;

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
    private readonly MenuItem _placementItem;
    private bool _disposed;
    private bool _zOrderCheckQueued;
    private IntPtr _hookedTaskbar;
    private IntPtr _foregroundHook;
    private IntPtr _taskbarReorderHook;
    private IntPtr _selfReorderHook;
    private readonly WinEventDelegate _winEventDelegate;
    private HwndSource? _windowSource;
    private bool _docked;
    private double? _floatingLeft;
    private double? _floatingTop;
    private bool _pointerDown;
    private bool _dragging;
    private Point _dragStartScreen;
    private double _dragStartLeft;
    private double _dragStartTop;
    private readonly DispatcherTimer _dragMoveTimer;
    private bool _dragStyle;
    private bool _dragMovePending;
    private double _dragPendingLeft;
    private double _dragPendingTop;
    private double _dragCurrentLeft;
    private double _dragCurrentTop;
    private double _dragDpiScaleX = 1;
    private double _dragDpiScaleY = 1;
    private Rect _dragWorkArea;
    private IntPtr _menuMouseHook;
    private LowLevelMouseProc? _menuMouseProc;
    private NativeRect _menuScreenRect;
    private IntPtr _dockedMouseHook;
    private LowLevelMouseProc? _dockedMouseProc;
    private bool _dockedPointerDown;
    private bool _dockedDragging;
    private NativePoint _dockedDragStart;
    private double _dockedDragStartLeft;
    private double _dockedDragStartTop;

    internal TaskbarStripWindow(MainWindow owner, MainViewModel viewModel)
    {
        var layout = LayoutStore.Load();
        _docked = layout.Docked;
        _floatingLeft = layout.Left;
        _floatingTop = layout.Top;

        InitializeComponent();
        _owner = owner;
        DataContext = viewModel;
        ApplyTheme();
        ApplySurfaceStyle();
        SizeChanged += Root_SizeChanged;

        _startupItem = new MenuItem
        {
            Header = "开机自动启动",
            IsCheckable = true
        };
        _startupItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            _owner.SetAutoStartFromMenu(_startupItem.IsChecked);
        };
        _placementItem = new MenuItem { Header = "浮动到任意位置" };
        _placementItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            ToggleDocking();
        };
        _winEventDelegate = OnWinEvent;

        _menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
            HasDropShadow = true
        };
        _menu.Items.Add(CreateItem("打开面板", (_, _) => _owner.ShowPanel()));
        _menu.Items.Add(CreateItem("立即刷新", (_, _) => _owner.RefreshFromMenu()));
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_placementItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(CreateItem("退出 Perch", (_, _) => _owner.ExitFromMenu()));
        _menu.Opened += (_, _) =>
        {
            _owner.OnStripMenuOpened();
            _startupItem.IsChecked = _owner.AutoStartEnabled;
            _placementItem.Header = _docked ? "浮动到任意位置" : "停靠到任务栏";
            Dispatcher.BeginInvoke(InstallMenuDismissHook, DispatcherPriority.Loaded);
        };
        _menu.Closed += (_, _) =>
        {
            UninstallMenuDismissHook();
            _owner.OnStripMenuClosed();
        };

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
            if (IsVisible && _docked)
            {
                EnsureWinEventHooks();
                PositionOnTaskbar();
                // Fallback only; foreground/reorder hooks usually fix z-order instantly.
                EnsureTaskbarDoesNotCover();
            }
        };

        _dragMoveTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8)
        };
        _dragMoveTimer.Tick += (_, _) => ApplyPendingDragMove();

        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = GetWindowLongPtr(handle, -20).ToInt64();
            // Stay out of the foreground so showing/positioning the strip never
            // deactivates the flyout. Mouse input still reaches the strip.
            SetWindowLongPtr(handle, -20, new IntPtr(style | 0x00000080 | 0x08000000));
            _windowSource = HwndSource.FromHwnd(handle);
            _windowSource?.AddHook(WindowProc);
            EnsureWinEventHooks();
        };
    }

    public bool IsFloating => !_docked;

    public void ShowStrip()
    {
        if (_disposed || IsVisible)
        {
            return;
        }

        ApplySurfaceStyle();
        Left = -10000;
        Top = -10000;
        Opacity = 0;
        Show();
        UpdateLayout();
        InstallDockedInputHook();
        if (_docked)
        {
            PositionOnTaskbar();
            EnsureWinEventHooks();
            EnsureTaskbarDoesNotCover();
        }
        else
        {
            PlaceFloating(_floatingLeft, _floatingTop);
        }

        Opacity = 1;
        _positionTimer.Start();
    }

    public void RefreshAutoStart(bool enabled)
    {
        _startupItem.IsChecked = enabled;
    }

    public void ToggleDocking()
    {
        if (_docked)
        {
            _docked = false;
            ApplySurfaceStyle();
            UpdateLayout();
            PlaceFloating(_floatingLeft, _floatingTop);
            SaveLayout();
        }
        else
        {
            DockToTaskbar();
        }
    }

    private void ApplySurfaceStyle()
    {
        var style = _dragStyle
            ? "DraggingSurfaceStyle"
            : _docked ? "DockedSurfaceStyle" : "FloatingSurfaceStyle";
        StripRoot.Style = (Style)FindResource(style);
    }

    private void BeginDragVisuals()
    {
        _docked = false;
        _dragStyle = true;
        ApplySurfaceStyle();
        var dpi = VisualTreeHelper.GetDpi(this);
        _dragDpiScaleX = dpi.DpiScaleX;
        _dragDpiScaleY = dpi.DpiScaleY;
        _dragWorkArea = SystemParameters.WorkArea;
        _dragCurrentLeft = Left;
        _dragCurrentTop = Top;
        _dragMovePending = false;
        _dragMoveTimer.Start();
        StripRoot.Cursor = Cursors.SizeAll;
    }

    private void QueueDragMove(double left, double top)
    {
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        _dragPendingLeft = Math.Clamp(left, _dragWorkArea.Left,
            Math.Max(_dragWorkArea.Left, _dragWorkArea.Right - stripWidth));
        _dragPendingTop = Math.Clamp(top, _dragWorkArea.Top,
            Math.Max(_dragWorkArea.Top, _dragWorkArea.Bottom - stripHeight));
        _dragMovePending = true;
    }

    private void ApplyPendingDragMove()
    {
        if (!_dragMovePending)
        {
            return;
        }

        _dragMovePending = false;
        _dragCurrentLeft = _dragPendingLeft;
        _dragCurrentTop = _dragPendingTop;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // Move the HWND directly. Updating Window.Left/Top for every mouse
        // sample forces a WPF property/layout round-trip and visibly stutters.
        SetWindowPos(
            handle, IntPtr.Zero,
            (int)Math.Round(_dragCurrentLeft * _dragDpiScaleX),
            (int)Math.Round(_dragCurrentTop * _dragDpiScaleY),
            0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    private void EndDragVisuals()
    {
        _dragMoveTimer.Stop();
        ApplyPendingDragMove();
        _dragStyle = false;
        ApplySurfaceStyle();
        StripRoot.Cursor = Cursors.Hand;
        Left = _dragCurrentLeft;
        Top = _dragCurrentTop;
        _floatingLeft = Left;
        _floatingTop = Top;
        SaveLayout();
    }

    private void ApplyTheme()
    {
        var light = true;
        try
        {
            var value = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 1);
            if (value is int intValue)
            {
                light = intValue != 0;
            }
        }
        catch
        {
            // Registry access is best-effort; light taskbar is the common case.
        }

        SetBrush("StripIconBrush", light ? Color.FromRgb(89, 101, 99) : Color.FromRgb(174, 185, 182));
        SetBrush("StripUnitBrush", light ? Color.FromRgb(107, 119, 117) : Color.FromRgb(174, 185, 182));
        SetBrush("StripValueHighBrush", light ? Color.FromRgb(15, 123, 95) : Color.FromRgb(74, 222, 128));
        SetBrush("StripValueMediumBrush", light ? Color.FromRgb(184, 134, 11) : Color.FromRgb(251, 191, 36));
        SetBrush("StripValueLowBrush", light ? Color.FromRgb(192, 57, 43) : Color.FromRgb(251, 113, 133));
        SetBrush("StripValueUnknownBrush", light ? Color.FromRgb(122, 134, 132) : Color.FromRgb(148, 163, 184));
        SetBrush("StripSeparatorBrush", light ? Color.FromArgb(38, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255));
        SetBrush("StripHoverBrush", light ? Color.FromArgb(16, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));
    }

    private void SetBrush(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Resources[key] = brush;
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_SETTINGCHANGE (theme/color settings) and WM_THEMECHANGED.
        if (message is 0x001A or 0x031A)
        {
            Dispatcher.BeginInvoke(new Action(ApplyTheme));
        }

        return IntPtr.Zero;
    }

    private MenuItem CreateItem(string header, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = header };
        item.Click += (sender, args) =>
        {
            _menu.IsOpen = false;
            handler(sender, args);
        };
        return item;
    }

    private void InstallMenuDismissHook()
    {
        UninstallMenuDismissHook();
        if (_disposed || !_menu.IsOpen)
        {
            return;
        }

        _menuScreenRect = GetMenuScreenRect();
        _menuMouseProc ??= MenuMouseHook;
        _menuMouseHook = SetWindowsHookEx(WhMouseLl, _menuMouseProc, GetModuleHandle(null), 0);
        if (_menuMouseHook == IntPtr.Zero)
        {
            _menuMouseHook = SetWindowsHookEx(WhMouseLl, _menuMouseProc, IntPtr.Zero, 0);
        }
    }

    private void UninstallMenuDismissHook()
    {
        if (_menuMouseHook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_menuMouseHook);
        _menuMouseHook = IntPtr.Zero;
    }

    private NativeRect GetMenuScreenRect()
    {
        if (PresentationSource.FromVisual(_menu) is HwndSource source &&
            source.Handle != IntPtr.Zero &&
            GetWindowRect(source.Handle, out var rect))
        {
            return rect;
        }

        try
        {
            var origin = _menu.PointToScreen(new Point(0, 0));
            var end = _menu.PointToScreen(new Point(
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

    private IntPtr MenuMouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _menu.IsOpen && IsMenuDismissClick(wParam))
        {
            var info = Marshal.PtrToStructure<LowLevelMouseInfo>(lParam);
            if (_menuScreenRect.Right > _menuScreenRect.Left &&
                !PtInRect(ref _menuScreenRect, info.Point))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
                {
                    if (!_disposed && _menu.IsOpen)
                    {
                        _menu.IsOpen = false;
                    }
                }));
            }
        }

        return CallNextHookEx(_menuMouseHook, nCode, wParam, lParam);
    }

    private static bool IsMenuDismissClick(IntPtr wParam)
    {
        return wParam.ToInt64() is 0x0201 or 0x0204 or 0x0207 or 0x020B or 0x020C;
    }

    private void InstallDockedInputHook()
    {
        if (_dockedMouseHook != IntPtr.Zero)
        {
            return;
        }

        _dockedMouseProc ??= DockedInputHook;
        _dockedMouseHook = SetWindowsHookEx(WhMouseLl, _dockedMouseProc, GetModuleHandle(null), 0);
        if (_dockedMouseHook == IntPtr.Zero)
        {
            _dockedMouseHook = SetWindowsHookEx(WhMouseLl, _dockedMouseProc, IntPtr.Zero, 0);
        }
    }

    private void UninstallDockedInputHook()
    {
        if (_dockedMouseHook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_dockedMouseHook);
        _dockedMouseHook = IntPtr.Zero;
    }

    private IntPtr DockedInputHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || _disposed)
        {
            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        var message = wParam.ToInt64();
        var info = Marshal.PtrToStructure<LowLevelMouseInfo>(lParam);

        if (_dockedPointerDown)
        {
            if (message == WmMouseMove)
            {
                var dx = info.Point.X - _dockedDragStart.X;
                var dy = info.Point.Y - _dockedDragStart.Y;
                if (!_dockedDragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4))
                {
                    _dockedDragging = true;
                    BeginDragVisuals();
                    _owner.HidePanel();
                }

                if (_dockedDragging)
                {
                    var left = _dockedDragStartLeft + dx / _dragDpiScaleX;
                    var top = _dockedDragStartTop + dy / _dragDpiScaleY;
                    QueueDragMove(left, top);
                }

                return new IntPtr(1);
            }

            if (message == WmLeftButtonUp)
            {
                _dockedPointerDown = false;
                if (_dockedDragging)
                {
                    _dockedDragging = false;
                    EndDragVisuals();
                }
                else
                {
                    _owner.ToggleFromStrip();
                }

                return new IntPtr(1);
            }

            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        if (!_docked || _menu.IsOpen || !IsVisible || ActualWidth <= 1 ||
            message != WmLeftButtonDown)
        {
            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        if (IsPointInsideStrip(info.Point) &&
            (IsTaskbarCoveringPoint(info.Point) || IsOwnStripAtPoint(info.Point)))
        {
            _dockedPointerDown = true;
            _dockedDragging = false;
            _dockedDragStart = info.Point;
            _dockedDragStartLeft = Left;
            _dockedDragStartTop = Top;
            return new IntPtr(1);
        }

        return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
    }

    private bool IsPointInsideStrip(NativePoint point)
    {
        var handle = new WindowInteropHelper(this).Handle;
        return handle != IntPtr.Zero &&
               GetWindowRect(handle, out var rect) &&
               PtInRect(ref rect, point);
    }

    private bool IsTaskbarCoveringPoint(NativePoint point)
    {
        var hit = WindowFromPoint(point);
        if (hit == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hit, GaRoot);
        if (root == IntPtr.Zero)
        {
            return false;
        }

        var className = new StringBuilder(256);
        if (GetClassNameW(root, className, className.Capacity) == 0)
        {
            return false;
        }

        var name = className.ToString();
        return name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    private bool IsOwnStripAtPoint(NativePoint point)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var hit = WindowFromPoint(point);
        return hit == handle || GetAncestor(hit, GaRoot) == handle;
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

        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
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
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        Left = area.Right - stripWidth - 12;
        Top = area.Bottom - stripHeight - 8;
    }

    private void PlaceFloating(double? left, double? top)
    {
        var area = SystemParameters.WorkArea;
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;

        if (left is null || top is null)
        {
            left = area.Right - stripWidth - 24;
            top = area.Bottom - stripHeight - 40;
        }

        Left = Math.Clamp(left.Value, area.Left + 8,
            Math.Max(area.Left + 8, area.Right - stripWidth - 8));
        Top = Math.Clamp(top.Value, area.Top + 8,
            Math.Max(area.Top + 8, area.Bottom - stripHeight - 8));
        _floatingLeft = Left;
        _floatingTop = Top;
    }

    private void ClampFloatingPosition()
    {
        if (_docked || !IsVisible)
        {
            return;
        }

        var area = SystemParameters.WorkArea;
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        var left = Math.Clamp(Left, area.Left + 8,
            Math.Max(area.Left + 8, area.Right - stripWidth - 8));
        var top = Math.Clamp(Top, area.Top + 8,
            Math.Max(area.Top + 8, area.Bottom - stripHeight - 8));
        if (Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5)
        {
            Left = left;
            Top = top;
        }

        _floatingLeft = Left;
        _floatingTop = Top;
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_dragStyle || !IsVisible || Left < -5000 || Top < -5000)
        {
            return;
        }

        if (_docked)
        {
            Dispatcher.BeginInvoke(PositionOnTaskbar, DispatcherPriority.Loaded);
        }
        else
        {
            ClampFloatingPosition();
        }
    }

    private void DockToTaskbar()
    {
        _dragMoveTimer.Stop();
        _dragStyle = false;
        _floatingLeft = Left;
        _floatingTop = Top;
        _docked = true;
        ApplySurfaceStyle();
        StripRoot.Cursor = Cursors.Hand;
        UpdateLayout();
        PositionOnTaskbar();
        EnsureWinEventHooks();
        EnsureTaskbarDoesNotCover();
        SaveLayout();
    }

    private void SaveLayout()
    {
        LayoutStore.Save(new StripLayout(_docked, _floatingLeft, _floatingTop));
    }

    /// <summary>
    /// Explorer's taskbar is also a topmost window and can occasionally be raised
    /// above our independent strip. A foreground/reorder hook lets us react as soon
    /// as that happens, instead of visibly polling and raising the strip every second.
    /// </summary>
    private void EnsureTaskbarDoesNotCover()
    {
        if (_disposed || !IsVisible || !_docked)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
        {
            return;
        }

        var point = new NativePoint
        {
            X = (rect.Left + rect.Right) / 2,
            Y = (rect.Top + rect.Bottom) / 2
        };
        var hit = WindowFromPoint(point);
        if (hit == IntPtr.Zero || hit == handle)
        {
            return;
        }

        var root = GetAncestor(hit, GaRoot);
        if (root == IntPtr.Zero)
        {
            return;
        }

        var className = new StringBuilder(256);
        if (GetClassNameW(root, className, className.Capacity) > 0)
        {
            var name = className.ToString();
            if (name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                SetWindowPos(
                    handle, HwndTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate);
            }
        }
    }

    private void EnsureWinEventHooks()
    {
        if (_disposed)
        {
            return;
        }

        var taskbar = TaskbarLocator.FindTaskbar();
        if (taskbar == _hookedTaskbar &&
            (_foregroundHook != IntPtr.Zero || _taskbarReorderHook != IntPtr.Zero || _selfReorderHook != IntPtr.Zero))
        {
            return;
        }

        UninstallWinEventHooks();
        if (taskbar == IntPtr.Zero)
        {
            return;
        }

        var taskbarThread = GetWindowThreadProcessId(taskbar, out var taskbarProcess);
        var selfThread = GetWindowThreadProcessId(
            new WindowInteropHelper(this).Handle, out var selfProcess);
        _foregroundHook = SetWinEventHook(
            EventSystemForeground, EventSystemForeground, IntPtr.Zero, _winEventDelegate,
            0, 0, WineventOutofcontext | WineventSkipownprocess);
        _taskbarReorderHook = SetWinEventHook(
            EventObjectReorder, EventObjectReorder, IntPtr.Zero, _winEventDelegate,
            taskbarProcess, taskbarThread, WineventOutofcontext | WineventSkipownprocess);
        _selfReorderHook = SetWinEventHook(
            EventObjectReorder, EventObjectReorder, IntPtr.Zero, _winEventDelegate,
            selfProcess, selfThread, WineventOutofcontext);
        _hookedTaskbar = taskbar;
    }

    private void UninstallWinEventHooks()
    {
        if (_foregroundHook != IntPtr.Zero)
        {
            UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        if (_taskbarReorderHook != IntPtr.Zero)
        {
            UnhookWinEvent(_taskbarReorderHook);
            _taskbarReorderHook = IntPtr.Zero;
        }

        if (_selfReorderHook != IntPtr.Zero)
        {
            UnhookWinEvent(_selfReorderHook);
            _selfReorderHook = IntPtr.Zero;
        }

        _hookedTaskbar = IntPtr.Zero;
    }

    private void OnWinEvent(
        IntPtr winEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint threadId, uint eventTime)
    {
        if (_disposed)
        {
            return;
        }

        if (eventType is EventSystemForeground or EventObjectReorder)
        {
            QueueZOrderCheck();
        }
    }

    private void QueueZOrderCheck()
    {
        if (_zOrderCheckQueued || _disposed)
        {
            return;
        }

        _zOrderCheckQueued = true;
        try
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _zOrderCheckQueued = false;
                if (!_disposed)
                {
                    EnsureTaskbarDoesNotCover();
                }
            }), DispatcherPriority.Send);
        }
        catch
        {
            _zOrderCheckQueued = false;
        }
    }

    private void UpdatePresence()
    {
        if (_disposed || _menu.IsOpen || _dragStyle)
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
            if (_docked)
            {
                PositionOnTaskbar();
            }
            else
            {
                PlaceFloating(_floatingLeft, _floatingTop);
            }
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

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        _pointerDown = true;
        _dragging = false;
        _dragStartScreen = PointToScreen(e.GetPosition(this));
        _dragStartLeft = Left;
        _dragStartTop = Top;
        StripRoot.CaptureMouse();
        e.Handled = true;
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pointerDown)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndPointerInteraction();
            return;
        }

        var current = PointToScreen(e.GetPosition(this));
        var deltaX = current.X - _dragStartScreen.X;
        var deltaY = current.Y - _dragStartScreen.Y;
        if (!_dragging && (Math.Abs(deltaX) > 4 || Math.Abs(deltaY) > 4))
        {
            _dragging = true;
            BeginDragVisuals();
            _owner.HidePanel();
        }

        if (!_dragging)
        {
            return;
        }

        var left = _dragStartLeft + deltaX / _dragDpiScaleX;
        var top = _dragStartTop + deltaY / _dragDpiScaleY;
        QueueDragMove(left, top);
        e.Handled = true;
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !_pointerDown)
        {
            return;
        }

        _pointerDown = false;
        StripRoot.ReleaseMouseCapture();
        StripRoot.Cursor = Cursors.Hand;

        if (_dragging)
        {
            _dragging = false;
            EndDragVisuals();
        }
        else
        {
            _owner.ToggleFromStrip();
        }

        e.Handled = true;
    }

    private void Root_LostMouseCapture(object sender, MouseEventArgs e)
    {
        EndPointerInteraction();
    }

    private void EndPointerInteraction()
    {
        if (!_pointerDown)
        {
            return;
        }

        _pointerDown = false;
        if (_dragging)
        {
            _dragging = false;
            EndDragVisuals();
        }

        StripRoot.Cursor = Cursors.Hand;
        if (StripRoot.IsMouseCaptured)
        {
            StripRoot.ReleaseMouseCapture();
        }
    }

    private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        e.Handled = true;
        _startupItem.IsChecked = _owner.AutoStartEnabled;
        _placementItem.Header = _docked ? "浮动到任意位置" : "停靠到任务栏";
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
        UninstallWinEventHooks();
        UninstallMenuDismissHook();
        UninstallDockedInputHook();
        _windowSource?.RemoveHook(WindowProc);
        _windowSource = null;
        _positionTimer.Stop();
        _dragMoveTimer.Stop();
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
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int GaRoot = 2;
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectReorder = 0x8004;
    private const uint WineventOutofcontext = 0x0000;
    private const uint WineventSkipownprocess = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private delegate void WinEventDelegate(
        IntPtr winEventHook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint threadId, uint eventTime);

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct LowLevelMouseInfo
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private const int WhMouseLl = 14;
    private const long WmMouseMove = 0x0200;
    private const long WmLeftButtonDown = 0x0201;
    private const long WmLeftButtonUp = 0x0202;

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
    private static extern bool PtInRect(ref NativeRect rect, NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
        WinEventDelegate callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr winEventHook);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
