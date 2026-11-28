using System.Runtime.InteropServices;
using System.Text;
using Perch.Models;

namespace Perch.Services;

internal sealed record XboxPnpInfo(string Name, int? Percent, string? Status, bool IsConnected);

internal sealed record XboxXInputInfo(uint Slot, byte BatteryType, byte BatteryLevel);

/// <summary>
/// Xbox Wireless Controller. Windows caches the exact BLE battery percentage in a
/// PnP device property (104EA319-…, property 2) and exposes a status string on
/// property 13. XInput is used as a live-connection/coarse-level fallback.
/// </summary>
internal sealed class XboxProvider
{
    private readonly object _gate = new();
    private int? _lastPercent;
    private DateTimeOffset? _lastSeen;

    public DeviceReading Read()
    {
        XboxPnpInfo? pnp = null;
        XboxXInputInfo? xinput = null;
        try
        {
            pnp = PnpBatteryReader.FindXbox();
        }
        catch (Exception ex)
        {
            Log.Warn($"Xbox PnP battery read failed: {ex.Message}");
        }

        try
        {
            xinput = XInputReader.FindConnected();
        }
        catch (Exception ex)
        {
            Log.Warn($"XInput read failed: {ex.Message}");
        }

        lock (_gate)
        {
            var pnpConnected = pnp?.IsConnected == true;
            var connected = pnpConnected || xinput is not null;
            var percent = pnpConnected ? pnp?.Percent : null;
            if (percent is null && connected && xinput is not null)
            {
                percent = CoarsePercent(xinput.BatteryLevel);
            }

            if (connected)
            {
                _lastSeen = DateTimeOffset.Now;
                if (percent is not null)
                {
                    _lastPercent = percent;
                }
            }

            var active = connected;
            var status = pnpConnected ? pnp?.Status : null;
            var charging = connected && status?.Contains("charging", StringComparison.OrdinalIgnoreCase) == true;
            var wired = connected && xinput?.BatteryType == 1; // BATTERY_TYPE_WIRED
            var approximate = connected && pnp?.Percent is null && xinput is not null;
            var full = charging && percent >= 100;

            return new DeviceReading(
                DeviceKind.Controller,
                "Xbox 手柄",
                wired ? "USB · 无线控制器" : "蓝牙 · 无线控制器",
                percent ?? _lastPercent,
                approximate,
                charging,
                full,
                wired,
                connected,
                active,
                _lastSeen,
                status);
        }
    }

    private static int? CoarsePercent(byte level) => level switch
    {
        0 => 8,   // empty
        1 => 25,  // low
        2 => 55,  // medium
        3 => 100, // full
        _ => null
    };
}

internal static class PnpBatteryReader
{
    private const uint DigcfPresent = 0x02;
    private const uint SpdrpFriendlyName = 0x0000000C;
    private const uint ErrorNotFound = 1168;
    private const uint ErrorNoSuchDevnode = 1187;
    private static readonly Guid BluetoothClassGuid = new("E0CBF06C-CD8B-4647-BB8A-263B43F0F974");
    private static readonly IntPtr InvalidHandleValue = new(-1);

    private static readonly DevPropKey BatteryPercentKey = new()
    {
        FmtId = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        Pid = 2
    };

    private static readonly DevPropKey BatteryStatusKey = new()
    {
        FmtId = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        Pid = 13
    };

    private static readonly DevPropKey DeviceConnectedKey = new()
    {
        FmtId = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"),
        Pid = 15
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct DevPropKey
    {
        public Guid FmtId;
        public uint Pid;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet, uint memberIndex, ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData,
        StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, uint property,
        out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet, ref SpDevInfoData deviceInfoData, ref DevPropKey propertyKey,
        out uint propertyType, byte[] propertyBuffer, uint propertyBufferSize,
        out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    public static XboxPnpInfo? FindXbox()
    {
        var classGuid = BluetoothClassGuid;
        var deviceInfoSet = SetupDiGetClassDevsW(
            ref classGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent);
        if (deviceInfoSet == InvalidHandleValue)
        {
            return null;
        }

        try
        {
            XboxPnpInfo? fallback = null;
            XboxPnpInfo? connectedFallback = null;
            for (var index = 0u; ; index++)
            {
                var info = new SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
                if (!SetupDiEnumDeviceInfo(deviceInfoSet, index, ref info))
                {
                    break;
                }

                var instanceId = new StringBuilder(512);
                if (!SetupDiGetDeviceInstanceIdW(
                        deviceInfoSet, ref info, instanceId, (uint)instanceId.Capacity, out _))
                {
                    continue;
                }

                if (!instanceId.ToString().StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = ReadStringProperty(deviceInfoSet, ref info)
                           ?? ReadRegistryString(deviceInfoSet, ref info, SpdrpFriendlyName)
                           ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var isController = name.Contains("xbox", StringComparison.OrdinalIgnoreCase) ||
                                   name.Contains("xinput", StringComparison.OrdinalIgnoreCase) ||
                                   name.Contains("controller", StringComparison.OrdinalIgnoreCase) ||
                                   name.Contains("手柄", StringComparison.OrdinalIgnoreCase);
                if (!isController)
                {
                    continue;
                }

                var percent = ReadNumericProperty(deviceInfoSet, ref info, BatteryPercentKey);
                var status = ReadStringProperty(deviceInfoSet, ref info, BatteryStatusKey);
                var connectedValue = ReadNumericProperty(deviceInfoSet, ref info, DeviceConnectedKey);
                var isConnected = connectedValue is null || connectedValue != 0;
                var candidate = new XboxPnpInfo(
                    name,
                    percent is >= 0 and <= 100 ? percent : null,
                    status,
                    isConnected);

                if (candidate.IsConnected)
                {
                    if (candidate.Percent is not null)
                    {
                        return candidate;
                    }

                    connectedFallback ??= candidate;
                }

                fallback ??= candidate;
            }

            return connectedFallback ?? fallback;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
    }

    private static string? ReadStringProperty(
        IntPtr deviceInfoSet, ref SpDevInfoData info, DevPropKey? key = null)
    {
        var propertyKey = key ?? new DevPropKey
        {
            FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            Pid = 14
        };
        var buffer = new byte[1024];
        if (!SetupDiGetDevicePropertyW(
                deviceInfoSet, ref info, ref propertyKey, out var type,
                buffer, (uint)buffer.Length, out var requiredSize, 0))
        {
            return null;
        }

        if (type != 0x00000012 || requiredSize < 2)
        {
            return null;
        }

        var length = (int)Math.Min(requiredSize, buffer.Length);
        return Encoding.Unicode.GetString(buffer, 0, length).TrimEnd('\0');
    }

    private static string? ReadRegistryString(
        IntPtr deviceInfoSet, ref SpDevInfoData info, uint property)
    {
        var buffer = new byte[1024];
        if (!SetupDiGetDeviceRegistryPropertyW(
                deviceInfoSet, ref info, property, out _, buffer,
                (uint)buffer.Length, out var requiredSize))
        {
            return null;
        }

        var length = (int)Math.Min(requiredSize, buffer.Length);
        return Encoding.Unicode.GetString(buffer, 0, length).TrimEnd('\0');
    }

    private static int? ReadNumericProperty(
        IntPtr deviceInfoSet, ref SpDevInfoData info, DevPropKey key)
    {
        var buffer = new byte[32];
        if (!SetupDiGetDevicePropertyW(
                deviceInfoSet, ref info, ref key, out var type,
                buffer, (uint)buffer.Length, out var requiredSize, 0))
        {
            var error = (uint)Marshal.GetLastWin32Error();
            if (error is not ErrorNotFound and not ErrorNoSuchDevnode)
            {
                Log.Warn($"Xbox property read failed: {error}");
            }

            return null;
        }

        if (requiredSize == 0)
        {
            return null;
        }

        return type switch
        {
            0x00000003 => buffer[0],
            0x00000004 => BitConverter.ToUInt16(buffer, 0),
            0x00000005 => (int)Math.Min(BitConverter.ToUInt32(buffer, 0), 255),
            0x00000011 => buffer[0] != 0 ? 1 : 0,
            _ => null
        };
    }
}

internal static class XInputReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftThumbX;
        public short LeftThumbY;
        public short RightThumbX;
        public short RightThumbY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(
        uint userIndex, uint deviceType, out XInputBatteryInformation batteryInformation);

    public static XboxXInputInfo? FindConnected()
    {
        try
        {
            for (var slot = 0u; slot < 4; slot++)
            {
                if (XInputGetState(slot, out _) != 0)
                {
                    continue;
                }

                if (XInputGetBatteryInformation(slot, 0, out var battery) != 0)
                {
                    battery = default;
                }

                return new XboxXInputInfo(slot, battery.BatteryType, battery.BatteryLevel);
            }
        }
        catch (DllNotFoundException)
        {
            // xinput1_4 is present in supported Windows versions; older systems simply
            // fall back to the PnP battery property.
        }
        catch (EntryPointNotFoundException)
        {
        }

        return null;
    }
}
