using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Perch.Models;
using Perch.Services;
using Perch.ViewModels;
using Application = System.Windows.Application;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace Perch;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private readonly DeviceMonitor _monitor = new();
    private readonly TaskbarStripWindow _strip;
    private readonly TrayService _tray;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _trimTimer;
    private bool _allowClose;
    private bool _suppressAutoHide;
    private bool _isHiding;
    private bool _captureScheduled;
    private bool _captured;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.AutoStart = StartupManager.IsEnabled();

        _hideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(280)
        };
        _hideTimer.Tick += HideTimer_Tick;
        _trimTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(10)
        };
        _trimTimer.Tick += TrimTimer_Tick;

        _tray = new TrayService(this);
        _strip = new TaskbarStripWindow(this, _viewModel);
        _strip.ShowStrip();
        _monitor.SnapshotReady += Monitor_SnapshotReady;
        _monitor.Start();
        Loaded += MainWindow_Loaded;
        SourceInitialized += MainWindow_SourceInitialized;
        // Quiet startup never opens the panel, so schedule the same idle trim
        // that would otherwise only be armed after the first hide.
        _trimTimer.Start();
    }

    public string? ScreenshotPath { get; init; }

    public bool AutoStartEnabled => _viewModel.AutoStart;

    public bool StripIsFloating => _strip.IsFloating;

    public StripTone CurrentStripTone => _strip.Tone;

    public bool StripTaskbarShadow => _strip.TaskbarShadow;

    public bool StripScreenShadow => _strip.ScreenShadow;

    public bool StripScreenBackdrop => _strip.ScreenBackdrop;

    public bool StripHideOnFullscreen => _strip.HideOnFullscreen;

    public void MoveStripToScreen()
    {
        _strip.MoveToScreen();
    }

    public void MoveStripToScreen(ScreenCorner corner)
    {
        _strip.MoveToScreen(corner);
    }

    public void SetStripTaskbarShadow(bool enabled)
    {
        _strip.SetTaskbarShadow(enabled);
    }

    public void SetStripScreenShadow(bool enabled)
    {
        _strip.SetScreenShadow(enabled);
    }

    public void SetStripScreenBackdrop(bool enabled)
    {
        _strip.SetScreenBackdrop(enabled);
    }

    public void SetStripHideOnFullscreen(bool enabled)
    {
        _strip.SetHideOnFullscreen(enabled);
    }

    public void DockStrip()
    {
        _strip.DockToTaskbar();
    }

    public void SetStripTone(StripTone tone)
    {
        _strip.SetTone(tone);
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ScreenshotPath) && !_captureScheduled)
        {
            _captureScheduled = true;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                CaptureScreenshotAndExit();
            };
            timer.Start();
        }
    }

    public void ShowPanel()
    {
        _trimTimer.Stop();
        CancelPendingHide();
        if (IsVisible && !_isHiding)
        {
            Activate();
            return;
        }

        _isHiding = false;
        Root.Opacity = 0;
        SlideTransform.Y = 8;
        // Avoid a one-frame flash at the default window location before layout settles.
        var workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left + 8, workArea.Right - Width - 12);
        Top = Math.Max(workArea.Top + 8, workArea.Bottom - 410);
        Show();
        UpdateLayout();
        if (_strip.IsFloating)
        {
            PositionWindowNextToStrip();
        }
        else
        {
            PositionWindow();
        }

        SetForegroundWindow(new WindowInteropHelper(this).Handle);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170))
        {
            EasingFunction = ease
        });
        SlideTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        Activate();
    }

    public void HidePanel()
    {
        if (!IsVisible || _isHiding)
        {
            return;
        }

        _isHiding = true;
        _hideTimer.Stop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if (!_isHiding)
            {
                return;
            }

            Hide();
            _isHiding = false;
            Root.Opacity = 1;
            SlideTransform.Y = 8;
            _trimTimer.Stop();
            _trimTimer.Start();
        };
        Root.BeginAnimation(OpacityProperty, fade);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, 4, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease });
    }

    public void ToggleFromStrip()
    {
        CancelPendingHide();
        if (IsVisible && !_isHiding)
        {
            HidePanel();
        }
        else
        {
            ShowPanel();
        }
    }

    // The tray icon and the taskbar strip share the same flyout and menu state.
    public void ToggleFromTray() => ToggleFromStrip();

    public void ShowPanelFromTray() => ShowPanel();

    public void RefreshFromMenu()
    {
        BeginRefresh();
    }

    public void SetAutoStartFromMenu(bool enabled)
    {
        if (!StartupManager.SetEnabled(enabled))
        {
            _tray.RefreshAutoStart(!enabled);
            _strip.RefreshAutoStart(!enabled);
            MessageBox.Show(this, "无法更新开机启动设置。", "Perch",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _viewModel.AutoStart = enabled;
        StartupToggle.IsChecked = enabled;
        _tray.RefreshAutoStart(enabled);
        _strip.RefreshAutoStart(enabled);
    }

    public void OnStripMenuOpened()
    {
        _suppressAutoHide = true;
        CancelPendingHide();
    }

    public void OnStripMenuClosed()
    {
        _suppressAutoHide = false;
        if (!IsVisible)
        {
            _trimTimer.Stop();
            _trimTimer.Start();
        }
    }

    public void OnTrayMenuOpened() => OnStripMenuOpened();

    public void OnTrayMenuClosed() => OnStripMenuClosed();

    public void ExitFromMenu()
    {
        DisposeResources();
        _allowClose = true;
        Application.Current.Shutdown();
    }

    public void DisposeResources()
    {
        _hideTimer.Stop();
        _trimTimer.Stop();
        _monitor.SnapshotReady -= Monitor_SnapshotReady;
        _monitor.Dispose();
        _strip.Dispose();
        _tray.Dispose();
    }

    private void PositionWindow()
    {
        var area = SystemParameters.WorkArea;
        var width = ActualWidth > 1 ? ActualWidth : Width;
        var height = ActualHeight > 1 ? ActualHeight : 420;
        Left = Math.Max(area.Left + 8, area.Right - width - 12);
        Top = Math.Max(area.Top + 8, area.Bottom - height - 12);
    }

    private void PositionWindowNextToStrip()
    {
        var area = SystemParameters.WorkArea;
        var width = ActualWidth > 1 ? ActualWidth : Width;
        var height = ActualHeight > 1 ? ActualHeight : 420;
        var stripWidth = _strip.ActualWidth > 1 ? _strip.ActualWidth : 186;
        var stripHeight = _strip.ActualHeight > 1 ? _strip.ActualHeight : _strip.Height;

        var left = _strip.Left;
        var top = _strip.Top + stripHeight + 10;
        if (top + height > area.Bottom - 8)
        {
            top = _strip.Top - height - 10;
        }

        if (left + width > area.Right - 8)
        {
            left = _strip.Left + stripWidth - width;
        }

        Left = Math.Clamp(left, area.Left + 8, Math.Max(area.Left + 8, area.Right - width - 8));
        Top = Math.Clamp(top, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - height - 8));
    }

    private void Monitor_SnapshotReady(DeviceSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_allowClose)
            {
                return;
            }

            _viewModel.Apply(snapshot);
            _tray.Update(snapshot);
            if (!_viewModel.IsRefreshing)
            {
                StopRefreshSpin();
            }
        }));
    }

    private void HideTimer_Tick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        if (!IsActive && IsVisible && !_suppressAutoHide)
        {
            HidePanel();
        }
    }

    private void TrimTimer_Tick(object? sender, EventArgs e)
    {
        _trimTimer.Stop();
        if (IsVisible || _suppressAutoHide)
        {
            return;
        }

        try
        {
            // The panel's WPF surfaces stay committed after Hide(). Once the user
            // has been idle for a while, return those physical pages to Windows;
            // they are faulted back in on the next open.
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
            SetProcessWorkingSetSize(
                Process.GetCurrentProcess().Handle,
                new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Working-set trimming is best-effort.
        }
    }

    private void CancelPendingHide()
    {
        _hideTimer.Stop();
    }

    private void BeginRefresh()
    {
        _viewModel.IsRefreshing = true;
        RefreshRotation.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(720))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
        _monitor.RefreshNow();
    }

    private void StopRefreshSpin()
    {
        RefreshRotation.BeginAnimation(RotateTransform.AngleProperty, null);
        RefreshRotation.Angle = 0;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        BeginRefresh();
    }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        HidePanel();
    }

    private void StartupToggle_Click(object sender, RoutedEventArgs e)
    {
        var enabled = StartupToggle.IsChecked == true;
        if (!StartupManager.SetEnabled(enabled))
        {
            _viewModel.AutoStart = !enabled;
            StartupToggle.IsChecked = !enabled;
            MessageBox.Show(this, "无法更新开机启动设置。", "Perch",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _viewModel.AutoStart = enabled;
        _tray.RefreshAutoStart(enabled);
        _strip.RefreshAutoStart(enabled);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HidePanel();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_suppressAutoHide || _isHiding)
        {
            return;
        }

        _hideTimer.Start();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        HidePanel();
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(handle, -20).ToInt64();
        SetWindowLongPtr(handle, -20, new IntPtr(style | 0x00000080)); // WS_EX_TOOLWINDOW
    }

    private void CaptureScreenshotAndExit()
    {
        if (_captured)
        {
            return;
        }

        _captured = true;
        try
        {
            UpdateLayout();
            var width = Math.Max(1, (int)Math.Ceiling(ActualWidth));
            var height = Math.Max(1, (int)Math.Ceiling(ActualHeight));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this);

            // Composite onto a neutral desktop-like backdrop so the shadow is visible in review.
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var background = new LinearGradientBrush(
                    System.Windows.Media.Color.FromRgb(231, 234, 238),
                    System.Windows.Media.Color.FromRgb(208, 214, 222), 45);
                context.DrawRectangle(background, null, new Rect(0, 0, width, height));
                context.DrawImage(bitmap, new Rect(0, 0, width, height));
            }

            var composed = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            composed.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(composed));
            var directory = Path.GetDirectoryName(ScreenshotPath!);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var stream = File.Create(ScreenshotPath!);
            encoder.Save(stream);
            Log.Info($"Screenshot written to {ScreenshotPath}");
        }
        catch (Exception ex)
        {
            Log.Error("Screenshot failed", ex);
        }
        finally
        {
            DisposeResources();
            _allowClose = true;
            Application.Current.Shutdown();
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr newValue);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);
}
