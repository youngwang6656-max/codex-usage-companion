using System.Numerics;
using CodexUsageCompanion.Windows;

namespace CodexUsageCompanion.EasterEggs;

public static class DragGeometry
{
    public static Vector2 Position(Vector2 cursor, Vector2 gripOffsetDips, double scale, PixelRect monitor)
    {
        Vector2 desired = cursor - gripOffsetDips * (float)scale;
        double margin = 4 * scale;
        return new Vector2(
            (float)Math.Clamp(desired.X, monitor.Left + margin, monitor.Right - margin),
            (float)Math.Clamp(desired.Y, monitor.Top + margin, monitor.Bottom - margin));
    }
}
