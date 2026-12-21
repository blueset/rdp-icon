using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RdpIconMonitor.Windows;

internal sealed record DockIcon(nint Source, byte[] Png)
{
    // Called off the UI thread: even WM_GETICON can block when the target is busy.
    internal static DockIcon? Read(WindowIdentity identity, DockIcon? previous)
    {
        var window = identity.Handle;
        NativeMethods.GetWindowThreadProcessId(window, out uint pid);
        if (pid != identity.ProcessId) return null;
        using var process = Process.GetProcessById(identity.ProcessId);
        if (process.StartTime.ToUniversalTime().Ticks != identity.ProcessStartTicks) return null;

        nint icon = NativeMethods.IconMessage(window, 0x007F, 1, 0);
        if (icon == 0) icon = NativeMethods.IconMessage(window, 0x007F, 0, 0);
        if (icon == 0) icon = GetClassLongPtrW(window, -14); // GCLP_HICON
        if (icon == 0) icon = GetClassLongPtrW(window, -34); // GCLP_HICONSM
        if (previous?.Source == icon) return previous;

        // FromHandle borrows the HICON; only the pixel snapshot belongs to the dock.
        using var source = icon != 0 ? Icon.FromHandle(icon) :
            process.MainModule?.FileName is string path ? Icon.ExtractIcon(path, 0, 48) : null;
        if (source is null) return null;
        using var bitmap = source.ToBitmap();
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return new(icon, stream.ToArray());
    }

    [DllImport("user32.dll")]
    private static extern nint GetClassLongPtrW(nint window, int index);
}
