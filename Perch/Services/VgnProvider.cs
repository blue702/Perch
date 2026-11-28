using Perch.Models;

namespace Perch.Services;

/// <summary>
/// VGN V98 Pro keyboard. Its vendor collection (usage FF1C:0092, report id 4)
/// answers a seven-byte "get battery" command. The response starts with
/// report id 4 and has the battery at offset 8 and the power status at offset 9.
/// </summary>
internal sealed class VgnProvider
{
    private const ushort VendorId = 0x320F;
    private const ushort ProductId = 0x5055;
    private const ushort UsagePage = 0xFF1C;
    private const ushort Usage = 0x0092;
    private const byte ReportId = 4;
    private const int ReportLength = 64;
    private const int ReadTimeoutMs = 650;
    private const int WriteTimeoutMs = 450;

    private readonly object _gate = new();
    private int? _percent;
    private bool _charging;
    private bool _full;
    private DateTimeOffset? _lastSeen;
    private DateTimeOffset? _lastSuccess;
    private bool _connected;

    public DeviceReading Read()
    {
        var found = false;
        var success = false;
        for (var attempt = 0; attempt < 2 && !success; attempt++)
        {
            var result = QueryOnce();
            found |= result.Found;
            success = result.Success;
            if (success)
            {
                lock (_gate)
                {
                    _percent = result.Percent;
                    _charging = result.Charging;
                    _full = result.Full;
                    _lastSeen = DateTimeOffset.Now;
                    _lastSuccess = _lastSeen;
                    _connected = true;
                }
            }
            else if (attempt == 0)
            {
                Thread.Sleep(120);
            }
        }

        lock (_gate)
        {
            if (found)
            {
                _connected = true;
            }
            else if (!success)
            {
                _connected = false;
            }

            var active = _lastSuccess is not null &&
                         DateTimeOffset.Now - _lastSuccess.Value < TimeSpan.FromSeconds(35);
            return new DeviceReading(
                DeviceKind.Keyboard,
                "VGN V98 Pro",
                "2.4G · 机械键盘",
                _percent,
                false,
                _charging,
                _full,
                _full || _charging,
                _connected,
                success || active,
                _lastSeen);
        }
    }

    private static (bool Found, bool Success, int? Percent, bool Charging, bool Full) QueryOnce()
    {
        IReadOnlyList<HidDeviceInfo> devices;
        try
        {
            devices = HidEnumerator.Enumerate(VendorId, ProductId, UsagePage, Usage);
        }
        catch (Exception ex)
        {
            Log.Warn($"VGN enumeration failed: {ex.Message}");
            return (false, false, null, false, false);
        }

        if (devices.Count == 0)
        {
            return (false, false, null, false, false);
        }

        try
        {
            using var device = new HidDevice(devices[0].Path, writable: true);
            var request = new byte[ReportLength];
            request[0] = ReportId;
            request[1] = 0;
            request[2] = 0;
            request[3] = 26; // get battery level
            request[4] = 6;
            request[5] = 0;
            request[6] = 0;
            device.Write(request, WriteTimeoutMs);

            var response = device.Read(ReportLength, ReadTimeoutMs);
            if (response is null || response.Length < 10)
            {
                return (true, false, null, false, false);
            }

            // Windows includes the report id in the buffer. The payload begins after it.
            var baseIndex = response[0] == ReportId ? 1 : 0;
            var commandIndex = baseIndex + 2;
            var batteryIndex = baseIndex + 7;
            var powerIndex = baseIndex + 8;
            if (batteryIndex >= response.Length ||
                powerIndex >= response.Length ||
                response[commandIndex] != 26)
            {
                Log.Warn($"VGN returned an unexpected frame: {Convert.ToHexString(response.AsSpan(0, Math.Min(16, response.Length)))}");
                return (true, false, null, false, false);
            }

            var battery = response[batteryIndex];
            if (battery > 100)
            {
                Log.Warn($"VGN returned an invalid battery value: {battery}");
                return (true, false, null, false, false);
            }

            var power = response[powerIndex];
            // Powered/charging is non-zero. A value of 2 at 100% means topped up.
            var full = power == 2 && battery >= 100;
            var charging = power != 0 && !full;
            return (true, true, battery, charging, full);
        }
        catch (Exception ex)
        {
            Log.Warn($"VGN battery query failed: {ex.Message}");
            return (true, false, null, false, false);
        }
    }
}
