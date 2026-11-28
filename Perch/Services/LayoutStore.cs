using System.IO;
using System.Text.Json;

namespace Perch.Services;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public enum StripTone
{
    Auto,
    Subtle,
    Bright
}

internal sealed class StripLayout
{
    public bool Docked { get; init; } = true;
    public double? Left { get; init; }
    public double? Top { get; init; }
    public ScreenCorner? Corner { get; init; }
    public StripTone Tone { get; init; } = StripTone.Auto;
    public bool TaskbarShadow { get; init; }
    public bool ScreenShadow { get; init; }
    public bool ScreenBackdrop { get; init; }
    public bool HideOnFullscreen { get; init; } = true;

    public static StripLayout Default => new();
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
