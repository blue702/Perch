using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Perch.Models;

namespace Perch.Services;

internal static class TrayIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon Create(DeviceSnapshot? snapshot)
    {
        using var bitmap = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);

        using var tilePath = RoundedRectangle(new RectangleF(1.5f, 1.5f, 29f, 29f), 8f);
        using var tileBrush = new SolidBrush(Color.FromArgb(240, 17, 22, 30));
        graphics.FillPath(tileBrush, tilePath);
        using var tileBorder = new Pen(Color.FromArgb(54, 255, 255, 255), 1f);
        graphics.DrawPath(tileBorder, tilePath);

        var connected = snapshot?.Devices.Where(d => d.IsConnected).ToList() ?? new List<DeviceReading>();
        var percent = connected.Where(d => d.Percent.HasValue)
            .Select(d => d.Percent!.Value)
            .DefaultIfEmpty(0)
            .Min();
        var known = connected.Any(d => d.Percent.HasValue);
        var charging = connected.Any(d => d.IsCharging);

        var color = !known
            ? Color.FromArgb(126, 139, 154)
            : charging
                ? Color.FromArgb(96, 165, 250)
                : percent >= 60
                    ? Color.FromArgb(94, 234, 212)
                    : percent >= 25
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(251, 113, 133);

        // Battery body: a small horizontal cell, readable at 16 px after downscaling.
        const float bodyX = 6f;
        const float bodyY = 11f;
        const float bodyW = 18f;
        const float bodyH = 10f;
        using var bodyPath = RoundedRectangle(new RectangleF(bodyX, bodyY, bodyW, bodyH), 2.5f);
        using var bodyFill = new SolidBrush(Color.FromArgb(32, color));
        graphics.FillPath(bodyFill, bodyPath);
        using var bodyPen = new Pen(Color.FromArgb(220, color), 1.5f);
        graphics.DrawPath(bodyPen, bodyPath);

        using var tipBrush = new SolidBrush(Color.FromArgb(220, color));
        graphics.FillRectangle(tipBrush, 24.5f, 14f, 2.2f, 4f);

        if (known && percent > 0)
        {
            var fillWidth = Math.Max(1.5f, (bodyW - 5f) * percent / 100f);
            using var fillPath = RoundedRectangle(
                new RectangleF(bodyX + 2.5f, bodyY + 2.5f, fillWidth, bodyH - 5f), 1.4f);
            using var fillBrush = new SolidBrush(color);
            graphics.FillPath(fillBrush, fillPath);
        }
        else if (!known)
        {
            using var unknownPen = new Pen(Color.FromArgb(160, color), 1.2f);
            graphics.DrawLine(unknownPen, 10f, 16f, 20f, 16f);
        }

        if (charging)
        {
            using var boltBrush = new SolidBrush(Color.FromArgb(240, 255, 255, 255));
            var bolt = new[]
            {
                new PointF(17.2f, 12.6f), new PointF(13.7f, 16.2f), new PointF(16.0f, 16.2f),
                new PointF(14.8f, 19.5f), new PointF(18.4f, 15.7f), new PointF(16.1f, 15.7f)
            };
            graphics.FillPolygon(boltBrush, bolt);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static string Signature(DeviceSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return "none";
        }

        var connected = snapshot.Devices.Where(d => d.IsConnected).ToList();
        var percent = connected.Where(d => d.Percent.HasValue)
            .Select(d => d.Percent!.Value)
            .DefaultIfEmpty(-1)
            .Min();
        return $"{percent}:{connected.Any(d => d.IsCharging)}:{connected.Count}";
    }

    private static GraphicsPath RoundedRectangle(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2f, Math.Min(rectangle.Width, rectangle.Height));
        var arc = new RectangleF(rectangle.Location, new SizeF(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = rectangle.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = rectangle.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = rectangle.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}
