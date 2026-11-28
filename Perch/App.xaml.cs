using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Perch.Services;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace Perch;

public partial class App : Application
{
    private const string MutexName = @"Local\Perch.PeripheralBattery";
    private const string ActivateEventName = @"Local\Perch.Activate";
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activationEvent;
    private Thread? _activationThread;
    private bool _ownsMutex;
    private volatile bool _shuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _instanceMutex = new Mutex(true, MutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            try
            {
                _activationEvent.Set();
            }
            catch
            {
                // If the existing instance is shutting down, there is nothing to activate.
            }

            Shutdown();
            return;
        }

        _activationThread = new Thread(() =>
        {
            while (_activationEvent.WaitOne())
            {
                if (_shuttingDown)
                {
                    break;
                }

                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!_shuttingDown && MainWindow is MainWindow window)
                        {
                            window.ShowPanel();
                        }
                    }));
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "Perch.Activate"
        };
        _activationThread.Start();

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var quiet = e.Args.Any(a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));
        var screenshot = e.Args
            .FirstOrDefault(a => a.StartsWith("--screenshot=", StringComparison.OrdinalIgnoreCase))
            ?.Substring("--screenshot=".Length);

        var window = new MainWindow { ScreenshotPath = screenshot };
        MainWindow = window;

        if (!quiet || !string.IsNullOrWhiteSpace(screenshot))
        {
            window.ShowPanel();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception", e.Exception);
        try
        {
            MessageBox.Show(
                "Perch 遇到一个错误，仍会留在托盘中运行。\n\n" + e.Exception.Message,
                "Perch",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch
        {
            // Ignore secondary UI failures.
        }

        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _shuttingDown = true;
        try
        {
            (MainWindow as MainWindow)?.DisposeResources();
        }
        catch
        {
            // Best effort during shutdown.
        }

        try
        {
            if (_ownsMutex)
            {
                _activationEvent?.Set();
                _activationThread?.Join(TimeSpan.FromMilliseconds(400));
            }
        }
        catch
        {
            // Shutdown is best effort.
        }

        _activationEvent?.Dispose();

        if (_ownsMutex)
        {
            try
            {
                _instanceMutex?.ReleaseMutex();
            }
            catch
            {
                // The mutex may already be abandoned during a forced exit.
            }
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
