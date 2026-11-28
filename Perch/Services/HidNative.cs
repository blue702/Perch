using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Perch.Services;

internal sealed record HidDeviceInfo(
    string Path,
    ushort VendorId,
    ushort ProductId,
    ushort UsagePage,
    ushort Usage,
    string Product,
    int InputReportByteLength,
    int OutputReportByteLength,
    int FeatureReportByteLength);

internal static class HidEnumerator
{
    private const uint DigcfPresent = 0x02;
    private const uint DigcfDeviceInterface = 0x10;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HiddAttributes
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public ushort Reserved0;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public ushort Reserved4;
        public ushort Reserved5;
        public ushort Reserved6;
        public ushort Reserved7;
        public ushort Reserved8;
        public ushort Reserved9;
        public ushort Reserved10;
        public ushort Reserved11;
        public ushort Reserved12;
        public ushort Reserved13;
        public ushort Reserved14;
        public ushort Reserved15;
        public ushort Reserved16;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, out HiddAttributes attributes);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetProductString(SafeFileHandle device, StringBuilder buffer, uint bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
        out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    private static HidpCaps? GetCaps(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var preparsed))
        {
            return null;
        }

        try
        {
            return HidP_GetCaps(preparsed, out var caps) == 0x00110000 ? caps : null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    private static string GetProductName(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(256);
        return HidD_GetProductString(handle, buffer, (uint)buffer.Capacity) ? buffer.ToString().Trim() : string.Empty;
    }

    private static SafeFileHandle OpenForQuery(string path)
    {
        var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        // Some collections disallow zero-access opens but permit a normal read handle.
        return CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
    }

    public static IReadOnlyList<HidDeviceInfo> Enumerate(
        ushort? vendorId = null,
        ushort? productId = null,
        ushort? usagePage = null,
        ushort? usage = null)
    {
        var results = new List<HidDeviceInfo>();
        HidD_GetHidGuid(out var hidGuid);
        var deviceInfoSet = SetupDiGetClassDevsW(
            ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (deviceInfoSet == InvalidHandleValue)
        {
            return results;
        }

        try
        {
            var index = 0u;
            while (true)
            {
                var interfaceData = new SpDeviceInterfaceData { CbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(
                        deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData))
                {
                    break;
                }

                index++;
                SetupDiGetDeviceInterfaceDetailW(
                    deviceInfoSet, ref interfaceData, IntPtr.Zero, 0, out var requiredSize, IntPtr.Zero);
                if (requiredSize == 0)
                {
                    continue;
                }

                var detail = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize, followed by the path.
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(
                            deviceInfoSet, ref interfaceData, detail, requiredSize, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    var path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        continue;
                    }

                    using var handle = OpenForQuery(path);
                    if (handle.IsInvalid)
                    {
                        continue;
                    }

                    var attributes = new HiddAttributes { Size = (uint)Marshal.SizeOf<HiddAttributes>() };
                    if (!HidD_GetAttributes(handle, out attributes))
                    {
                        continue;
                    }

                    if (vendorId is not null && attributes.VendorID != vendorId)
                    {
                        continue;
                    }

                    if (productId is not null && attributes.ProductID != productId)
                    {
                        continue;
                    }

                    var caps = GetCaps(handle);
                    if (caps is null)
                    {
                        continue;
                    }

                    if (usagePage is not null && caps.Value.UsagePage != usagePage)
                    {
                        continue;
                    }

                    if (usage is not null && caps.Value.Usage != usage)
                    {
                        continue;
                    }

                    results.Add(new HidDeviceInfo(
                        path,
                        attributes.VendorID,
                        attributes.ProductID,
                        caps.Value.UsagePage,
                        caps.Value.Usage,
                        GetProductName(handle),
                        caps.Value.InputReportByteLength,
                        caps.Value.OutputReportByteLength,
                        caps.Value.FeatureReportByteLength));
                }
                finally
                {
                    Marshal.FreeHGlobal(detail);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return results;
    }
}

/// <summary>
/// A small overlapped HID reader/writer. HID reads must use an exact report-sized
/// buffer, and a timeout requires CancelIoEx so the app never blocks on a sleeping device.
/// </summary>
internal sealed class HidDevice : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 258;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeOverlapped
    {
        public IntPtr Internal;
        public IntPtr InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public IntPtr EventHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetNumInputBuffers(SafeFileHandle device, uint numberBuffers);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        SafeFileHandle file, IntPtr buffer, uint bytesToRead, out uint bytesRead, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(
        SafeFileHandle file, IntPtr buffer, uint bytesToWrite, out uint bytesWritten, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEventW(
        IntPtr eventAttributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset,
        [MarshalAs(UnmanagedType.Bool)] bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(
        SafeFileHandle file, ref NativeOverlapped overlapped, out uint bytesTransferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle file, ref NativeOverlapped overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    private readonly SafeFileHandle _handle;
    private bool _disposed;

    public HidDevice(string path, bool writable)
    {
        var access = writable ? GenericRead | GenericWrite : GenericRead;
        _handle = CreateFileW(
            path, access, FileShareRead | FileShareWrite, IntPtr.Zero,
            OpenExisting, FileFlagOverlapped, IntPtr.Zero);
        if (_handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            _handle.Dispose();
            throw new Win32Exception(error, $"Cannot open HID collection ({error})");
        }

        HidD_SetNumInputBuffers(_handle, 64);
    }

    public byte[]? Read(int reportLength, int timeoutMilliseconds)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(HidDevice));
        }

        var buffer = Marshal.AllocHGlobal(reportLength);
        var eventHandle = CreateEventW(IntPtr.Zero, true, false, null);
        try
        {
            if (eventHandle == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateEvent failed");
            }

            var overlapped = new NativeOverlapped { EventHandle = eventHandle };
            var pending = ReadFile(_handle, buffer, (uint)reportLength, out _, ref overlapped);
            if (!pending)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorIoPending)
                {
                    throw new Win32Exception(error, "HID read failed");
                }
            }

            var wait = WaitForSingleObject(eventHandle, (uint)Math.Max(1, timeoutMilliseconds));
            if (wait == WaitTimeout)
            {
                CancelIoEx(_handle, ref overlapped);
                WaitForSingleObject(eventHandle, 1000);
                GetOverlappedResult(_handle, ref overlapped, out _, false);
                return null;
            }

            if (wait != WaitObject0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HID read wait failed");
            }

            if (!GetOverlappedResult(_handle, ref overlapped, out var transferred, false))
            {
                var error = Marshal.GetLastWin32Error();
                if (error == 995) // ERROR_OPERATION_ABORTED
                {
                    return null;
                }

                throw new Win32Exception(error, "HID read completion failed");
            }

            if (transferred == 0)
            {
                return Array.Empty<byte>();
            }

            var result = new byte[transferred];
            Marshal.Copy(buffer, result, 0, (int)transferred);
            return result;
        }
        finally
        {
            if (eventHandle != IntPtr.Zero)
            {
                CloseHandle(eventHandle);
            }

            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Write(byte[] report, int timeoutMilliseconds)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(HidDevice));
        }

        var buffer = Marshal.AllocHGlobal(report.Length);
        var eventHandle = CreateEventW(IntPtr.Zero, true, false, null);
        try
        {
            if (eventHandle == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateEvent failed");
            }

            Marshal.Copy(report, 0, buffer, report.Length);
            var overlapped = new NativeOverlapped { EventHandle = eventHandle };
            var pending = WriteFile(_handle, buffer, (uint)report.Length, out _, ref overlapped);
            if (!pending)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorIoPending)
                {
                    throw new Win32Exception(error, "HID write failed");
                }
            }

            var wait = WaitForSingleObject(eventHandle, (uint)Math.Max(1, timeoutMilliseconds));
            if (wait == WaitTimeout)
            {
                CancelIoEx(_handle, ref overlapped);
                WaitForSingleObject(eventHandle, 1000);
                GetOverlappedResult(_handle, ref overlapped, out _, false);
                throw new TimeoutException("HID write timed out");
            }

            if (wait != WaitObject0 || !GetOverlappedResult(_handle, ref overlapped, out _, false))
            {
                var error = Marshal.GetLastWin32Error();
                throw new Win32Exception(error, "HID write completion failed");
            }
        }
        finally
        {
            if (eventHandle != IntPtr.Zero)
            {
                CloseHandle(eventHandle);
            }

            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _handle.Dispose();
    }
}
