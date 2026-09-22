using System.Numerics;
using System.Runtime.InteropServices;
using CodexUsageCompanion.Windows;

namespace CodexUsageCompanion.EasterEggs;

internal static class EasterEggNative
{
    public static bool LeftButtonDown => (GetAsyncKeyState(1) & 0x8000) != 0;

    public static Vector2 Cursor()
    {
        if (!GetCursorPos(out NativePoint point))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new Vector2(point.X, point.Y);
    }

    public static Vector2 DraggedCenter(Vector2 cursor, Vector2 gripOffsetDips, double scale)
    {
        Vector2 point = cursor - gripOffsetDips * (float)scale;
        nint monitor = MonitorFromPoint(new NativePoint { X = (int)point.X, Y = (int)point.Y }, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return point;
        return DragGeometry.Position(cursor, gripOffsetDips, scale,
            new PixelRect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
