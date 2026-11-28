using System.Drawing;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Perch.Models;
using Forms = System.Windows.Forms;

namespace Perch.Services;

internal sealed class TrayService : IDisposable
{
    private const int MaxRetiredIcons = 4;

    private readonly MainWindow _owner;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly ContextMenu _menu;
    private readonly MenuItem _startupItem;
    private readonly MenuItem _dockItem;
    private readonly MenuItem[] _toneItems;
    private readonly MenuItem _moveToScreenItem;
    private readonly MenuItem _moreItem;
    private readonly MenuItem[] _moreCornerItems;
    private readonly MenuItem _taskbarShadowItem;
    private readonly MenuItem _screenShadowItem;
    private readonly MenuItem _screenBackdropItem;
    private readonly MenuItem _fullscreenHideItem;
    private readonly ContextMenuDismissal _menuDismissal;
    private readonly List<Icon> _retiredIcons = new();
    private Icon? _currentIcon;
    private string _signature = string.Empty;
    private DateTimeOffset _lastToggle = DateTimeOffset.MinValue;
    private bool _disposed;

    public TrayService(MainWindow owner)
    {
        _owner = owner;
        _currentIcon = TrayIconFactory.Create(null);
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "Perch · 外设电量",
            Visible = true
        };
        _notifyIcon.MouseClick += OnMouseClick;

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
        _dockItem = CreateItem("停靠到任务栏", (_, _) => _owner.DockStrip());
        _moveToScreenItem = CreateItem("移动到屏幕", (_, _) => _owner.MoveStripToScreen());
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
            _owner.SetStripTaskbarShadow(_taskbarShadowItem.IsChecked);
        };
        _screenShadowItem = new MenuItem { Header = "屏幕阴影", IsCheckable = true };
        _screenShadowItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            _owner.SetStripScreenShadow(_screenShadowItem.IsChecked);
        };
        _screenBackdropItem = new MenuItem { Header = "屏幕背景", IsCheckable = true };
        _screenBackdropItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            _owner.SetStripScreenBackdrop(_screenBackdropItem.IsChecked);
        };
        _fullscreenHideItem = new MenuItem { Header = "全屏时隐藏浮层", IsCheckable = true };
        _fullscreenHideItem.Click += (_, _) =>
        {
            _menu!.IsOpen = false;
            _owner.SetStripHideOnFullscreen(_fullscreenHideItem.IsChecked);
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

        _menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
            HasDropShadow = true
        };
        _menu.Items.Add(CreateItem("打开面板", (_, _) => _owner.ShowPanelFromTray()));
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
            _owner.OnTrayMenuOpened();
            _startupItem.IsChecked = _owner.AutoStartEnabled;
            _dockItem.Visibility = _owner.StripIsFloating ? Visibility.Visible : Visibility.Collapsed;
            _moreItem.Header = "更多位置  ›";
            foreach (var item in _moreCornerItems)
            {
                item.Visibility = Visibility.Collapsed;
            }

            _taskbarShadowItem.IsChecked = _owner.StripTaskbarShadow;
            _screenShadowItem.IsChecked = _owner.StripScreenShadow;
            _screenBackdropItem.IsChecked = _owner.StripScreenBackdrop;
            _fullscreenHideItem.IsChecked = _owner.StripHideOnFullscreen;
            for (var index = 0; index < _toneItems.Length; index++)
            {
                _toneItems[index].IsChecked = (StripTone)index == _owner.CurrentStripTone;
            }
        };
        _menu.Closed += (_, _) => _owner.OnTrayMenuClosed();
        _menuDismissal = new ContextMenuDismissal(_menu);
    }

    public void Update(DeviceSnapshot snapshot)
    {
        var text = BuildTooltip(snapshot);
        if (text.Length > 120)
        {
            text = text[..117] + "…";
        }

        if (!string.Equals(_notifyIcon.Text, text, StringComparison.Ordinal))
        {
            _notifyIcon.Text = text;
        }

        var signature = TrayIconFactory.Signature(snapshot);
        if (signature == _signature)
        {
            return;
        }

        try
        {
            var next = TrayIconFactory.Create(snapshot);
            var previous = _currentIcon;
            _currentIcon = next;
            _notifyIcon.Icon = next;
            if (previous is not null)
            {
                // Keep old handles alive briefly: Explorer can still reference the
                // previous HICON while it processes the update, and disposing it
                // immediately can leave a blank notification-area slot.
                _retiredIcons.Add(previous);
                if (_retiredIcons.Count > MaxRetiredIcons)
                {
                    _retiredIcons[0].Dispose();
                    _retiredIcons.RemoveAt(0);
                }
            }

            _signature = signature;
        }
        catch (Exception ex)
        {
            Log.Warn($"Cannot update tray icon: {ex.Message}");
        }
    }

    public void RefreshAutoStart(bool enabled)
    {
        _startupItem.IsChecked = enabled;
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

    private MenuItem CreateMoreCornerItem(string header, ScreenCorner corner)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) =>
        {
            _menu.IsOpen = false;
            _owner.MoveStripToScreen(corner);
        };
        return item;
    }

    private MenuItem CreateToneItem(string header, StripTone tone)
    {
        var item = new MenuItem { Header = header, IsCheckable = true };
        item.Click += (_, _) =>
        {
            _menu.IsOpen = false;
            _owner.SetStripTone(tone);
        };
        return item;
    }

    private static string BuildTooltip(DeviceSnapshot snapshot)
    {
        if (snapshot.Devices.Count == 0)
        {
            return "Perch · 正在读取外设…";
        }

        var text = new StringBuilder("Perch · 外设电量");
        foreach (var device in snapshot.Devices)
        {
            var value = device.IsConnected
                ? device.Percent is null
                    ? "—"
                    : device.IsApproximate
                        ? $"≈{device.Percent}%"
                        : $"{device.Percent}%"
                : "未连接";
            text.AppendLine().Append(device.Name).Append("  ").Append(value);
        }

        return text.ToString();
    }

    private void OnMouseClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Right)
        {
            _menu.PlacementTarget = _owner.IsVisible ? _owner : null;
            _menu.Placement = PlacementMode.MousePoint;
            _menu.IsOpen = true;
            return;
        }

        if (e.Button != Forms.MouseButtons.Left)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        if (now - _lastToggle < TimeSpan.FromMilliseconds(280))
        {
            return;
        }

        _lastToggle = now;
        _owner.ToggleFromTray();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _menuDismissal.Dispose();
        _notifyIcon.MouseClick -= OnMouseClick;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
        _currentIcon = null;
        foreach (var icon in _retiredIcons)
        {
            icon.Dispose();
        }

        _retiredIcons.Clear();

        if (_menu.IsOpen)
        {
            _menu.IsOpen = false;
        }
    }
}
