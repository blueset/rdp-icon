using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace RdpIconMonitor.Windows;

internal sealed record MonitorDisplay(string DeviceName, Rectangle Bounds, Rectangle WorkingArea, bool Primary)
{
    public static IReadOnlyList<MonitorDisplay> Enumerate()
    {
        var displays = new List<MonitorDisplay>();
        int error = 0;
        bool completed = EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfoW(monitor, ref info))
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }
            displays.Add(new(info.DeviceName, ToRectangle(info.Bounds), ToRectangle(info.Work), (info.Flags & 1) != 0));
            return true;
        }, 0);
        if (!completed)
            throw new Win32Exception(error != 0 ? error : Marshal.GetLastWin32Error(), "Cannot enumerate displays.");
        return displays;
    }

    private static Rectangle ToRectangle(NativeMethods.Rect rect) =>
        Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeMethods.Rect Bounds;
        public NativeMethods.Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, nint bounds, nint data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
