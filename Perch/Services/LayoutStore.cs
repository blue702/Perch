using System.IO;
using System.Text.Json;

namespace Perch.Services;

internal enum StripCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

internal sealed record StripLayout(bool Docked, StripCorner Corner)
{
    public static StripLayout Default => new(true, StripCorner.BottomRight);
}

internal static class LayoutStore
{
    private static readonly object Gate = new();
    private static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Perch");
    private static readonly string FilePath = Path.Combine(DirectoryPath, "layout.json");

    public static StripLayout Load()
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath))
                {
                    return StripLayout.Default;
                }

                return JsonSerializer.Deserialize<StripLayout>(File.ReadAllText(FilePath))
                       ?? StripLayout.Default;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Cannot load strip layout: {ex.Message}");
            return StripLayout.Default;
        }
    }

    public static void Save(StripLayout layout)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirectoryPath);
                var json = JsonSerializer.Serialize(layout);
                var temporary = FilePath + ".tmp";
                File.WriteAllText(temporary, json);
                File.Move(temporary, FilePath, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Cannot save strip layout: {ex.Message}");
        }
    }
}
