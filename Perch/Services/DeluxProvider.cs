using Perch.Models;

namespace Perch.Services;

/// <summary>
/// Delux's 8K receiver exposes a five-byte notification collection. The mouse
/// pushes "03 model 40 state percent" on report id 3 every two seconds while awake.
/// It is a listen-only protocol: no writes are needed, which keeps the mouse asleep
/// when it wants to sleep.
/// </summary>
internal sealed class DeluxProvider : IDisposable
{
    private const ushort VendorId = 0x1D57;
    private const ushort ProductId = 0xFA65;
    private const ushort UsagePage = 0x000A;
    private const ushort Usage = 0x0000;
    private const byte BatteryEvent = 0x40;

    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;
    private int? _percent;
    private bool _charging;
    private DateTimeOffset? _lastSeen;
    private int _model = -1;
    private bool _receiverPresent;

    public void Start()
    {
        _thread = new Thread(ListenLoop)
        {
            IsBackground = true,
            Name = "Perch.DeluxHid"
        };
        _thread.Start();
    }

    public DeviceReading Read()
    {
        lock (_gate)
        {
            var active = _lastSeen is not null &&
                         DateTimeOffset.Now - _lastSeen.Value < TimeSpan.FromSeconds(10);
            var connected = _receiverPresent && active;
            return new DeviceReading(
                DeviceKind.Mouse,
                "Delux 鼠标",
                "2.4G · 无线鼠标",
                _percent,
                false,
                _charging,
                false,
                false,
                connected,
                active,
                _lastSeen,
                _model >= 0 ? $"型号标识 0x{_model:X2}" : null);
        }
    }

    private void ListenLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HidDeviceInfo? info = null;
            try
            {
                info = HidEnumerator.Enumerate(VendorId, ProductId, UsagePage, Usage).FirstOrDefault();
            }
            catch (Exception ex)
            {
                Log.Warn($"Delux enumeration failed: {ex.Message}");
            }

            if (info is null)
            {
                lock (_gate)
                {
                    _receiverPresent = false;
                }

                Wait(TimeSpan.FromSeconds(3));
                continue;
            }

            lock (_gate)
            {
                _receiverPresent = true;
            }

            try
            {
                using var device = new HidDevice(info.Path, writable: false);
                var readLength = Math.Max(5, info.InputReportByteLength);
                while (!_cts.IsCancellationRequested)
                {
                    var report = device.Read(readLength, 2000);
                    if (report is null)
                    {
                        continue;
                    }

                    if (report.Length < 5 || report[0] != 3 || report[2] != BatteryEvent)
                    {
                        continue;
                    }

                    var percent = report[4];
                    if (percent > 100)
                    {
                        continue;
                    }

                    lock (_gate)
                    {
                        _model = report[1];
                        _percent = percent;
                        _charging = report[3] == 3; // 3 = on the cable / charging
                        _lastSeen = DateTimeOffset.Now;
                        _receiverPresent = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Delux listener reconnecting: {ex.Message}");
                lock (_gate)
                {
                    _receiverPresent = false;
                }

                Wait(TimeSpan.FromSeconds(2));
            }
        }
    }

    private void Wait(TimeSpan delay)
    {
        try
        {
            _cts.Token.WaitHandle.WaitOne(delay);
        }
        catch
        {
            // Shutting down.
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _thread?.Join(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Background thread; nothing else to clean.
        }

        _cts.Dispose();
    }
}
