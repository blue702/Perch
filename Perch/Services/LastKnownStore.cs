using System.IO;
using System.Text.Json;
using Perch.Models;

namespace Perch.Services;

internal static class LastKnownStore
{
    private static readonly object Gate = new();
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Perch");
    private static readonly string FilePath = Path.Combine(DirectoryPath, "last-known.json");

    public static Dictionary<DeviceKind, DeviceReading> Load()
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath))
                {
                    return new Dictionary<DeviceKind, DeviceReading>();
                }

                var json = File.ReadAllText(FilePath);
                var entries = JsonSerializer.Deserialize<List<DeviceReading>>(json);
                if (entries is null)
                {
                    return new Dictionary<DeviceKind, DeviceReading>();
                }

                var result = new Dictionary<DeviceKind, DeviceReading>();
                foreach (var entry in entries)
                {
                    if (entry.Percent is null)
                    {
                        continue;
                    }

                    if (entry.LastSeen is { } lastSeen &&
                        DateTimeOffset.Now - lastSeen > TimeSpan.FromDays(14))
                    {
                        continue;
                    }

                    result[entry.Kind] = entry;
                }

                return result;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Cannot load last-known battery values: {ex.Message}");
            return new Dictionary<DeviceKind, DeviceReading>();
        }
    }

    public static void Save(IEnumerable<DeviceReading> readings)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirectoryPath);
                var entries = readings.Where(r => r.Percent is not null).ToList();
                if (entries.Count == 0)
                {
                    return;
                }

                var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions
                {
                    WriteIndented = false
                });
                var temporary = FilePath + ".tmp";
                File.WriteAllText(temporary, json);
                File.Move(temporary, FilePath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Cannot save last-known battery values: {ex.Message}");
        }
    }
}
