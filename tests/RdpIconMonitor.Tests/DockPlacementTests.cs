using RdpIconMonitor.Dock;

namespace RdpIconMonitor.Tests;

public class DockPlacementTests
{
    [Theory]
    [InlineData(96, 191, 22)]
    [InlineData(144, 286, 33)]
    [InlineData(192, 320, 44)]
    public void ScaledSizeRoundsUpAndFitsNegativeOriginDisplay(int dpi, int width, int height)
    {
        var area = new Rectangle(-320, -180, 320, 180);
        Size size = DockPlacement.PixelSize(190.5, 22, (uint)dpi, area);
        Assert.Equal(new Size(width, height), size);
        Assert.Equal(new Point(-width, -height), DockPlacement.Clamp(Point.Empty, area, size));
    }

    [Theory]
    [InlineData(-100, -100, 100, 50)]
    [InlineData(240, 160, 120, 100)]
    public void ClampKeepsTheDockInsideTheWorkingArea(
        int desiredX,
        int desiredY,
        int expectedX,
        int expectedY)
    {
        Point result = DockPlacement.Clamp(
            new(desiredX, desiredY),
            new(100, 50, 240, 150),
            new(220, 100));

        Assert.Equal(new Point(expectedX, expectedY), result);
    }

    [Fact]
    public void DefaultLocationUsesThePhysicalMonitorWorkingArea()
    {
        var workingArea = new Rectangle(1920, -420, 2560, 1400);
        var size = new Size(240, 126);

        Point result = DockPlacement.DefaultLocation(workingArea, size, margin: 8);

        Assert.Equal(new Point(4232, 846), result);
    }

    [Fact]
    public void BottomAlignedLocationPreservesTheBottomEdgeAcrossCollapseAndExpand()
    {
        var workingArea = new Rectangle(0, 0, 1920, 1080);
        var expandedBounds = new Rectangle(1600, 800, 240, 200);

        Point collapsed = DockPlacement.BottomAlignedLocation(
            expandedBounds,
            new(240, 22),
            workingArea);
        Point expanded = DockPlacement.BottomAlignedLocation(
            new(collapsed, new Size(240, 22)),
            expandedBounds.Size,
            workingArea);

        Assert.Equal(new Point(1600, 978), collapsed);
        Assert.Equal(expandedBounds.Location, expanded);
    }
}
