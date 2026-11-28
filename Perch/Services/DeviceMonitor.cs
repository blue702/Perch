using Perch.Models;

namespace Perch.Services;

internal sealed class DeviceMonitor : IDisposable
{
    private readonly VgnProvider _vgn = new();
    private readonly DeluxProvider _delux = new();
    private readonly XboxProvider _xbox = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private Task? _loop;
    private bool _forceRefresh = true;
    private bool _disposed;
    private DeviceReading? _lastVgn;
    private DeviceReading? _lastXbox;
    private readonly Dictionary<DeviceKind, DeviceReading> _lastKnown = LastKnownStore.Load();
    private string _savedSignature = string.Empty;

    public event Action<DeviceSnapshot>? SnapshotReady;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _delux.Start();
        _loop = Task.Run(LoopAsync);
    }

    public void RefreshNow()
    {
        if (_disposed)
        {
            return;
        }

        _forceRefresh = true;
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private async Task LoopAsync()
    {
        var nextVgn = DateTimeOffset.MinValue;
        var nextXbox = DateTimeOffset.MinValue;

        while (!_cts.IsCancellationRequested)
        {
            var now = DateTimeOffset.Now;
            var force = _forceRefresh;
            _forceRefresh = false;

            if (force || now >= nextVgn)
            {
                try
                {
                    _lastVgn = await Task.Run(_vgn.Read, _cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warn($"VGN provider error: {ex.Message}");
                    _lastVgn = new DeviceReading(
                        DeviceKind.Keyboard, "VGN V98 Pro", "2.4G · 机械键盘",
                        _lastVgn?.Percent, false, false, false, false,
                        false, false, _lastVgn?.LastSeen);
                }

                nextVgn = DateTimeOffset.Now.AddSeconds(10);
            }

            if (force || now >= nextXbox)
            {
                try
                {
                    _lastXbox = await Task.Run(_xbox.Read, _cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warn($"Xbox provider error: {ex.Message}");
                }

                nextXbox = DateTimeOffset.Now.AddSeconds(10);
            }

            var devices = new List<DeviceReading>(3);
            if (_lastVgn is not null)
            {
                devices.Add(MergeLastKnown(_lastVgn));
            }

            devices.Add(MergeLastKnown(_delux.Read()));
            if (_lastXbox is not null)
            {
                devices.Add(MergeLastKnown(_lastXbox));
            }

            foreach (var reading in devices)
            {
                if (reading.Percent is not null)
                {
                    _lastKnown[reading.Kind] = reading;
                }
            }

            SaveIfChanged(devices);
            SnapshotReady?.Invoke(new DeviceSnapshot(devices, DateTimeOffset.Now));

            try
            {
                var signaled = await _wake.WaitAsync(TimeSpan.FromSeconds(2), _cts.Token).ConfigureAwait(false);
                if (signaled)
                {
                    _forceRefresh = true;
                    while (_wake.CurrentCount > 0)
                    {
                        _wake.Wait(0);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private DeviceReading MergeLastKnown(DeviceReading reading)
    {
        if (reading.Percent is not null ||
            !_lastKnown.TryGetValue(reading.Kind, out var cached) ||
            cached.Percent is null)
        {
            return reading;
        }

        return reading with
        {
            Percent = cached.Percent,
            IsApproximate = cached.IsApproximate,
            IsCharging = false,
            IsFull = false,
            IsWired = false,
            IsActive = false,
            LastSeen = cached.LastSeen
        };
    }

    private void SaveIfChanged(IReadOnlyList<DeviceReading> devices)
    {
        var signature = string.Join("|", devices
            .Where(d => d.Percent is not null)
            .OrderBy(d => d.Kind)
            .Select(d => $"{d.Kind}:{d.Percent}:{d.IsApproximate}"));
        if (signature.Length == 0 || signature == _savedSignature)
        {
            return;
        }

        _savedSignature = signature;
        LastKnownStore.Save(devices);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }

        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Shutdown is best-effort.
        }

        _delux.Dispose();
        _cts.Dispose();
        _wake.Dispose();
    }
}
