using System.Drawing;

namespace RdpIconMonitor.Dock;

internal static class DockPlacement
{
    public static Point DefaultLocation(Rectangle workingArea, Size size, int margin) =>
        Clamp(new(
            workingArea.Right - size.Width - margin,
            workingArea.Bottom - size.Height - margin), workingArea, size);

    public static Point Clamp(Point desired, Rectangle workingArea, Size size) => new(
        Math.Clamp(desired.X, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - size.Width)),
        Math.Clamp(desired.Y, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - size.Height)));

    public static Point BottomAlignedLocation(Rectangle previousBounds, Size newSize, Rectangle workingArea) =>
        Clamp(new(previousBounds.Left, previousBounds.Bottom - newSize.Height), workingArea, newSize);

    public static Size PixelSize(double width, double height, uint dpi, Rectangle workingArea) =>
        new(Math.Min(workingArea.Width, (int)Math.Ceiling(width * dpi / 96)),
            Math.Min(workingArea.Height, (int)Math.Ceiling(height * dpi / 96)));
}
