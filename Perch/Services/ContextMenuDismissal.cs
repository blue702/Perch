using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;

namespace Perch.Services;

/// <summary>
/// WPF menus in a non-activating layered window do not reliably receive the
/// normal click-away notification. A nearly transparent full-screen click
/// catcher is shown just below the menu. Clicking it closes the menu; the menu
/// itself stays above the catcher and remains fully clickable.
/// </summary>
internal sealed class ContextMenuDismissal : IDisposable
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;

    private readonly ContextMenu _menu;
    private readonly Dispatcher _dispatcher;
    private Window? _catcher;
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
        _dispatcher.BeginInvoke(ShowCatcher, DispatcherPriority.ApplicationIdle);
    }

    private void ShowCatcher()
    {
        if (_disposed || !_menu.IsOpen || _catcher is not null)
        {
            return;
        }

        var catcher = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            Topmost = true,
            Left = SystemParameters.VirtualScreenLeft,
            Top = SystemParameters.VirtualScreenTop,
            Width = SystemParameters.VirtualScreenWidth,
            Height = SystemParameters.VirtualScreenHeight
        };
        catcher.MouseDown += (_, _) =>
        {
            if (_menu.IsOpen)
            {
                _menu.IsOpen = false;
            }

            catcher.Close();
        };
        catcher.Closed += (_, _) =>
        {
            if (ReferenceEquals(_catcher, catcher))
            {
                _catcher = null;
            }
        };

        _catcher = catcher;
        catcher.Show();

        var menuHandle = GetMenuHandle();
        if (menuHandle != IntPtr.Zero)
        {
            // Put the transparent catcher directly below the menu in z-order.
            SetWindowPos(
                new WindowInteropHelper(catcher).Handle,
                menuHandle,
                0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    private IntPtr GetMenuHandle()
    {
        return PresentationSource.FromVisual(_menu) is HwndSource source
            ? source.Handle
            : IntPtr.Zero;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_catcher is not null)
        {
            var catcher = _catcher;
            _catcher = null;
            catcher.Close();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _menu.Opened -= OnOpened;
        _menu.Closed -= OnClosed;
        if (_catcher is not null)
        {
            _catcher.Close();
            _catcher = null;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);
}
