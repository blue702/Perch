using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media.Effects;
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
    private ScreenCorner? _floatingCorner;
    private StripTone _tone;
    private bool _taskbarShadow;
    private bool _screenShadow;
    private bool _screenBackdrop;
    private bool _hideOnFullscreen;
    private bool _lightTheme = true;
    private bool _lastFullscreen;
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
    private readonly MenuItem _dockItem;
    private readonly MenuItem[] _toneItems;
    private readonly MenuItem _moveToScreenItem;
    private readonly MenuItem _moreItem;
    private readonly MenuItem[] _moreCornerItems;
    private readonly MenuItem _taskbarShadowItem;
    private readonly MenuItem _screenShadowItem;
    private readonly MenuItem _screenBackdropItem;
    private readonly MenuItem _fullscreenHideItem;
    private readonly DropShadowEffect _taskbarShadowEffect;
    private readonly DropShadowEffect _screenShadowEffect;
    private readonly SolidColorBrush _screenBackdropBrush;
    private readonly ContextMenuDismissal _menuDismissal;
    private IntPtr _dockedMouseHook;
    private LowLevelMouseProc? _dockedMouseProc;
    private bool _dockedClickPending;
    private bool _dockedRightClickPending;

    internal TaskbarStripWindow(MainWindow owner, MainViewModel viewModel)
    {
        var layout = LayoutStore.Load();
        _docked = layout.Docked;
        _floatingLeft = layout.Left;
        _floatingTop = layout.Top;
        _floatingCorner = layout.Corner;
        _tone = layout.Tone;
        _taskbarShadow = layout.TaskbarShadow;
        _screenShadow = layout.ScreenShadow;
        _screenBackdrop = layout.ScreenBackdrop;
        _hideOnFullscreen = layout.HideOnFullscreen;

        InitializeComponent();
        _taskbarShadowEffect = CreateShadowEffect(10, 2, 0.30);
        _screenShadowEffect = CreateShadowEffect(12, 3, 0.40);
        _screenBackdropBrush = new SolidColorBrush(Color.FromArgb(0xB8, 18, 22, 28));
        _screenBackdropBrush.Freeze();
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
        _dockItem = CreateItem("停靠到任务栏", (_, _) => DockToTaskbar());
        _moveToScreenItem = CreateItem("移动到屏幕", (_, _) => MoveToScreen());
        _toneItems = new[]
        {
            CreateToneItem("自动（悬停提亮）", StripTone.Auto),
            CreateToneItem("淡雅", StripTone.Subtle),
            CreateToneItem("明亮", StripTone.Bright)
        };
        _taskbarShadowItem = new MenuItem { Header = "任务栏阴影", IsCheckable = true };
        _taskbarShadowItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            SetTaskbarShadow(_taskbarShadowItem.IsChecked);
        };
        _screenShadowItem = new MenuItem { Header = "屏幕阴影", IsCheckable = true };
        _screenShadowItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            SetScreenShadow(_screenShadowItem.IsChecked);
        };
        _screenBackdropItem = new MenuItem { Header = "屏幕背景", IsCheckable = true };
        _screenBackdropItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            SetScreenBackdrop(_screenBackdropItem.IsChecked);
        };
        _fullscreenHideItem = new MenuItem { Header = "全屏时隐藏浮层", IsCheckable = true };
        _fullscreenHideItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            SetHideOnFullscreen(_fullscreenHideItem.IsChecked);
        };

        _moreItem = new MenuItem
        {
            Header = "更多位置  ›",
            StaysOpenOnClick = true
        };
        _moreCornerItems = new[]
        {
            CreateMoreCornerItem("左上角", ScreenCorner.TopLeft),
            CreateMoreCornerItem("右上角", ScreenCorner.TopRight),
            CreateMoreCornerItem("左下角", ScreenCorner.BottomLeft),
            CreateMoreCornerItem("右下角", ScreenCorner.BottomRight)
        };
        foreach (var item in _moreCornerItems)
        {
            item.Visibility = Visibility.Collapsed;
        }

        _moreItem.Click += (_, _) =>
        {
            var expand = _moreCornerItems[0].Visibility != Visibility.Visible;
            foreach (var item in _moreCornerItems)
            {
                item.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            }

            _moreItem.Header = expand ? "收起位置  ⌃" : "更多位置  ›";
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
        _menu.Items.Add(CreateSection("位置"));
        _menu.Items.Add(_moveToScreenItem);
        _menu.Items.Add(_moreItem);
        foreach (var item in _moreCornerItems)
        {
            _menu.Items.Add(item);
        }

        _menu.Items.Add(_dockItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(CreateSection("显示"));
        foreach (var item in _toneItems)
        {
            _menu.Items.Add(item);
        }

        _menu.Items.Add(new Separator());
        _menu.Items.Add(_taskbarShadowItem);
        _menu.Items.Add(_screenShadowItem);
        _menu.Items.Add(_screenBackdropItem);
        _menu.Items.Add(_fullscreenHideItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(CreateItem("退出 Perch", (_, _) => _owner.ExitFromMenu()));
        _menu.Opened += (_, _) =>
        {
            _owner.OnStripMenuOpened();
            _startupItem.IsChecked = _owner.AutoStartEnabled;
            _dockItem.Visibility = _docked ? Visibility.Collapsed : Visibility.Visible;
            _moreItem.Header = "更多位置  ›";
            foreach (var item in _moreCornerItems)
            {
                item.Visibility = Visibility.Collapsed;
            }

            _taskbarShadowItem.IsChecked = _taskbarShadow;
            _screenShadowItem.IsChecked = _screenShadow;
            _screenBackdropItem.IsChecked = _screenBackdrop;
            _fullscreenHideItem.IsChecked = _hideOnFullscreen;
            for (var index = 0; index < _toneItems.Length; index++)
            {
                _toneItems[index].IsChecked = (StripTone)index == _tone;
            }
        };
        _menu.Closed += (_, _) =>
        {
            _owner.OnStripMenuClosed();
        };
        _menuDismissal = new ContextMenuDismissal(_menu);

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
            RestoreFloatingPosition();
        }

        Opacity = 1;
        _positionTimer.Start();
    }

    public void RefreshAutoStart(bool enabled)
    {
        _startupItem.IsChecked = enabled;
    }

    public StripTone Tone => _tone;

    public bool TaskbarShadow => _taskbarShadow;

    public bool ScreenShadow => _screenShadow;

    public bool ScreenBackdrop => _screenBackdrop;

    public bool HideOnFullscreen => _hideOnFullscreen;

    public void MoveToScreen()
    {
        _dragMoveTimer.Stop();
        _dragStyle = false;
        _pointerDown = false;
        _docked = false;
        ApplySurfaceStyle();
        UpdateLayout();
        if (_floatingCorner is { } corner)
        {
            SetCornerPosition(corner);
        }
        else
        {
            PlaceFloating(_floatingLeft, _floatingTop);
        }

        SaveLayout();
    }

    public void MoveToScreen(ScreenCorner corner)
    {
        _dragMoveTimer.Stop();
        _dragStyle = false;
        _pointerDown = false;
        _docked = false;
        ApplySurfaceStyle();
        UpdateLayout();
        SetCornerPosition(corner);
        SaveLayout();
    }

    private void SetCornerPosition(ScreenCorner corner)
    {
        _floatingCorner = corner;
        var fullscreen = IsFullscreenAppForeground();
        var area = fullscreen ? GetMonitorArea() : SystemParameters.WorkArea;
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        var margin = fullscreen ? 0 : 16;

        Left = corner is ScreenCorner.TopLeft or ScreenCorner.BottomLeft
            ? area.Left + margin
            : area.Right - stripWidth - margin;
        Top = corner is ScreenCorner.TopLeft or ScreenCorner.TopRight
            ? area.Top + margin
            : area.Bottom - stripHeight - margin;
        _floatingLeft = Left;
        _floatingTop = Top;
    }

    private void RestoreFloatingPosition()
    {
        if (_floatingCorner is { } corner)
        {
            SetCornerPosition(corner);
        }
        else
        {
            PlaceFloating(_floatingLeft, _floatingTop);
        }
    }

    public void SetTone(StripTone tone)
    {
        _tone = tone;
        ApplySurfaceStyle();
        SaveLayout();
    }

    public void SetTaskbarShadow(bool enabled)
    {
        _taskbarShadow = enabled;
        ApplySurfaceStyle();
        SaveLayout();
    }

    public void SetScreenShadow(bool enabled)
    {
        _screenShadow = enabled;
        ApplySurfaceStyle();
        SaveLayout();
    }

    public void SetScreenBackdrop(bool enabled)
    {
        _screenBackdrop = enabled;
        ApplySurfaceStyle();
        SaveLayout();
    }

    public void SetHideOnFullscreen(bool enabled)
    {
        _hideOnFullscreen = enabled;
        SaveLayout();
        UpdatePresence();
    }

    private void ApplySurfaceStyle()
    {
        var style = _dragStyle
            ? "DraggingSurfaceStyle"
            : _docked
                ? "DockedSurfaceStyle"
                : _tone switch
                {
                    StripTone.Subtle => "FloatingSubtleStyle",
                    StripTone.Bright => "FloatingBrightStyle",
                    _ => "FloatingAutoStyle"
                };
        StripRoot.Style = (Style)FindResource(style);
        StripRoot.Effect = _dragStyle
            ? null
            : _docked
                ? _taskbarShadow ? _taskbarShadowEffect : null
                : _screenShadow ? _screenShadowEffect : null;

        if (!_docked && _screenBackdrop)
        {
            StripRoot.Background = _screenBackdropBrush;
        }
        else
        {
            StripRoot.ClearValue(Border.BackgroundProperty);
        }

        ApplyPalette();
    }

    private void BeginDragVisuals()
    {
        if (_docked)
        {
            return;
        }

        _dragStyle = true;
        ApplySurfaceStyle();
        var dpi = VisualTreeHelper.GetDpi(this);
        _dragDpiScaleX = dpi.DpiScaleX;
        _dragDpiScaleY = dpi.DpiScaleY;
        _dragWorkArea = GetPositioningArea();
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

        // Move the HWND directly; updating Window.Left/Top per sample stutters.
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
        _floatingCorner = null;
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

        _lightTheme = light;
        ApplyPalette();
    }

    private void ApplyPalette()
    {
        if (!_docked && _screenBackdrop)
        {
            SetBrush("StripIconBrush", Color.FromRgb(226, 232, 240));
            SetBrush("StripUnitBrush", Color.FromRgb(203, 213, 225));
            SetBrush("StripValueHighBrush", Color.FromRgb(110, 231, 183));
            SetBrush("StripValueMediumBrush", Color.FromRgb(250, 204, 21));
            SetBrush("StripValueLowBrush", Color.FromRgb(252, 165, 165));
            SetBrush("StripValueUnknownBrush", Color.FromRgb(148, 163, 184));
            SetBrush("StripSeparatorBrush", Color.FromArgb(64, 255, 255, 255));
            return;
        }

        SetBrush("StripIconBrush", _lightTheme ? Color.FromRgb(89, 101, 99) : Color.FromRgb(174, 185, 182));
        SetBrush("StripUnitBrush", _lightTheme ? Color.FromRgb(107, 119, 117) : Color.FromRgb(174, 185, 182));
        SetBrush("StripValueHighBrush", _lightTheme ? Color.FromRgb(15, 123, 95) : Color.FromRgb(74, 222, 128));
        SetBrush("StripValueMediumBrush", _lightTheme ? Color.FromRgb(184, 134, 11) : Color.FromRgb(251, 191, 36));
        SetBrush("StripValueLowBrush", _lightTheme ? Color.FromRgb(192, 57, 43) : Color.FromRgb(251, 113, 133));
        SetBrush("StripValueUnknownBrush", _lightTheme ? Color.FromRgb(122, 134, 132) : Color.FromRgb(148, 163, 184));
        SetBrush("StripSeparatorBrush", _lightTheme ? Color.FromArgb(38, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255));
        SetBrush("StripHoverBrush", _lightTheme ? Color.FromArgb(16, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));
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

    private static MenuItem CreateSection(string header)
    {
        return new MenuItem
        {
            Header = header,
            Tag = "Section",
            Focusable = false,
            IsHitTestVisible = false
        };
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

    private MenuItem CreateToneItem(string header, StripTone tone)
    {
        var item = new MenuItem { Header = header, IsCheckable = true };
        item.Click += (_, _) =>
        {
            _menu.IsOpen = false;
            SetTone(tone);
        };
        return item;
    }

    private MenuItem CreateMoreCornerItem(string header, ScreenCorner corner)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) =>
        {
            _menu.IsOpen = false;
            MoveToScreen(corner);
        };
        return item;
    }

    private static DropShadowEffect CreateShadowEffect(double blur, double depth, double opacity)
    {
        var effect = new DropShadowEffect
        {
            BlurRadius = blur,
            ShadowDepth = depth,
            Direction = 270,
            Opacity = opacity,
            Color = Color.FromRgb(0, 0, 0)
        };
        effect.Freeze();
        return effect;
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
        if (_dockedRightClickPending)
        {
            if (message == WmRightButtonUp)
            {
                _dockedRightClickPending = false;
                OpenContextMenu();
                return new IntPtr(1);
            }

            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        if (_dockedClickPending)
        {
            if (message == WmLeftButtonUp)
            {
                _dockedClickPending = false;
                var info = Marshal.PtrToStructure<LowLevelMouseInfo>(lParam);
                if (IsPointInsideStrip(info.Point))
                {
                    _owner.ToggleFromStrip();
                }

                return new IntPtr(1);
            }

            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        if (!_docked || _menu.IsOpen || !IsVisible || ActualWidth <= 1)
        {
            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        if (message != WmLeftButtonDown && message != WmRightButtonDown)
        {
            return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
        }

        var down = Marshal.PtrToStructure<LowLevelMouseInfo>(lParam);
        if (IsPointInsideStrip(down.Point) && IsTaskbarCoveringPoint(down.Point))
        {
            if (message == WmLeftButtonDown)
            {
                _dockedClickPending = true;
            }
            else
            {
                _dockedRightClickPending = true;
            }

            return new IntPtr(1);
        }

        return CallNextHookEx(_dockedMouseHook, nCode, wParam, lParam);
    }

    private void OpenContextMenu()
    {
        _startupItem.IsChecked = _owner.AutoStartEnabled;
        _menu.PlacementTarget = StripRoot;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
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
        var area = GetPositioningArea();
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;

        if (left is null || top is null)
        {
            left = area.Right - stripWidth - 24;
            top = area.Bottom - stripHeight - 40;
        }

        Left = Math.Clamp(left.Value, area.Left,
            Math.Max(area.Left, area.Right - stripWidth));
        Top = Math.Clamp(top.Value, area.Top,
            Math.Max(area.Top, area.Bottom - stripHeight));
        _floatingLeft = Left;
        _floatingTop = Top;
    }

    private void ClampFloatingPosition()
    {
        if (_docked || !IsVisible)
        {
            return;
        }

        var area = GetPositioningArea();
        var stripWidth = ActualWidth > 1 ? ActualWidth : 186;
        var stripHeight = ActualHeight > 1 ? ActualHeight : Height;
        var left = Math.Clamp(Left, area.Left,
            Math.Max(area.Left, area.Right - stripWidth));
        var top = Math.Clamp(Top, area.Top,
            Math.Max(area.Top, area.Bottom - stripHeight));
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
            if (_floatingCorner is { } corner)
            {
                SetCornerPosition(corner);
            }
            else
            {
                ClampFloatingPosition();
            }
        }
    }

    public void DockToTaskbar()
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
        LayoutStore.Save(new StripLayout
        {
            Docked = _docked,
            Left = _floatingLeft,
            Top = _floatingTop,
            Corner = _floatingCorner,
            Tone = _tone,
            TaskbarShadow = _taskbarShadow,
            ScreenShadow = _screenShadow,
            ScreenBackdrop = _screenBackdrop,
            HideOnFullscreen = _hideOnFullscreen
        });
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
        var fullscreenChanged = fullscreen != _lastFullscreen;
        _lastFullscreen = fullscreen;
        var shouldHide = fullscreen && (_docked || _hideOnFullscreen);
        if (shouldHide)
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
                RestoreFloatingPosition();
            }
        }
        else if (fullscreenChanged && !_docked)
        {
            if (_floatingCorner is { } corner)
            {
                SetCornerPosition(corner);
            }
            else
            {
                ClampFloatingPosition();
            }
        }
    }

    private Rect GetPositioningArea()
    {
        if (!IsFullscreenAppForeground())
        {
            return SystemParameters.WorkArea;
        }

        return GetMonitorArea();
    }

    private Rect GetMonitorArea()
    {
        var fallback = SystemParameters.WorkArea;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return fallback;
        }

        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { CbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info))
        {
            return fallback;
        }

        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return fallback;
        }

        var transform = source.CompositionTarget.TransformFromDevice;
        var topLeft = transform.Transform(new Point(info.Monitor.Left, info.Monitor.Top));
        var bottomRight = transform.Transform(new Point(info.Monitor.Right, info.Monitor.Bottom));
        var width = bottomRight.X - topLeft.X;
        var height = bottomRight.Y - topLeft.Y;
        return width > 0 && height > 0
            ? new Rect(topLeft.X, topLeft.Y, width, height)
            : fallback;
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
        if (e.ChangedButton != MouseButton.Left || _docked)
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
        if (!_pointerDown || _docked)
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
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        e.Handled = true;
        if (!_pointerDown)
        {
            _owner.ToggleFromStrip();
            return;
        }

        _pointerDown = false;
        if (StripRoot.IsMouseCaptured)
        {
            StripRoot.ReleaseMouseCapture();
        }

        if (_dragging)
        {
            _dragging = false;
            EndDragVisuals();
        }
        else
        {
            _owner.ToggleFromStrip();
        }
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
        OpenContextMenu();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UninstallWinEventHooks();
        UninstallDockedInputHook();
        _menuDismissal.Dispose();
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
    private const long WmLeftButtonDown = 0x0201;
    private const long WmLeftButtonUp = 0x0202;
    private const long WmRightButtonDown = 0x0204;
    private const long WmRightButtonUp = 0x0205;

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
