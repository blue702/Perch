namespace Perch.Models;

internal enum DeviceKind
{
    Keyboard,
    Mouse,
    Controller
}

internal sealed record DeviceReading(
    DeviceKind Kind,
    string Name,
    string Detail,
    int? Percent,
    bool IsApproximate,
    bool IsCharging,
    bool IsFull,
    bool IsWired,
    bool IsConnected,
    bool IsActive,
    DateTimeOffset? LastSeen,
    string? Note = null);

internal sealed record DeviceSnapshot(
    IReadOnlyList<DeviceReading> Devices,
    DateTimeOffset GeneratedAt);
