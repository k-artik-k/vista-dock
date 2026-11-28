using VistaDock.Core.Configuration;
using VistaDock.Core.Dock;

namespace VistaDock.Core.Tests;

public sealed class DockLayoutCalculatorTests
{
    private static readonly MonitorGeometry Standard1080p = new(
        @"\\.\DISPLAY1",
        new IntRect(0, 0, 1920, 1080),
        new IntRect(0, 0, 1920, 1032), // Windows taskbar occupies bottom 48px
        true,
        1.0);

    [Fact]
    public void TopEdge_CentersHorizontallyAtTopOfWorkingArea()
    {
        var req = new DockPlacementRequest(DockEdges.Top, DockAlignments.Center, 0, 6, 8, 500, 74, 48, 120, false);
        var res = DockLayoutCalculator.Calculate(Standard1080p, req);

        Assert.True(res.IsHorizontal);
        Assert.Equal(6, res.WindowBounds.Top);
        Assert.Equal(1920 / 2, res.ShelfBoundsScreen.Left + res.ShelfBoundsScreen.Width / 2);
    }

    [Fact]
    public void BottomEdge_RespectsTaskbarWorkingAreaAndClearance()
    {
        var req = new DockPlacementRequest(DockEdges.Bottom, DockAlignments.Center, 0, 6, 10, 500, 74, 48, 120, false);
        var res = DockLayoutCalculator.Calculate(Standard1080p, req);

        Assert.True(res.IsHorizontal);
        // Bottom of dock window must sit cleanly above WorkingArea.Bottom (1032) - edgeSpacing (6) - clearance (10)
        Assert.True(res.WindowBounds.Bottom <= 1032 - 16);
        Assert.True(res.ShelfBoundsScreen.Bottom <= 1032 - 16);
    }

    [Theory]
    [InlineData(DockEdges.Left, false)]
    [InlineData(DockEdges.Right, false)]
    [InlineData(DockEdges.Top, true)]
    [InlineData(DockEdges.Bottom, true)]
    public void AllFourEdges_ProduceCorrectOrientationAndStayInsideWorkingArea(string edge, bool expectedHorizontal)
    {
        var req = new DockPlacementRequest(edge, DockAlignments.Center, 0, 6, 8, 420, 72, 48, 100, false);
        var res = DockLayoutCalculator.Calculate(Standard1080p, req);

        Assert.Equal(expectedHorizontal, res.IsHorizontal);
        Assert.True(res.ShelfBoundsScreen.Left >= Standard1080p.WorkingArea.Left);
        Assert.True(res.ShelfBoundsScreen.Top >= Standard1080p.WorkingArea.Top);
        Assert.True(res.ShelfBoundsScreen.Right <= Standard1080p.WorkingArea.Right);
        Assert.True(res.ShelfBoundsScreen.Bottom <= Standard1080p.WorkingArea.Bottom);
    }

    [Fact]
    public void AutoHide_LeavesVisiblePeekStripInsideWorkingAreaEdge()
    {
        var req = new DockPlacementRequest(DockEdges.Top, DockAlignments.Center, 0, 6, 8, 500, 74, 48, 120, IsHidden: true, AutoHidePeekPx: 4);
        var res = DockLayoutCalculator.Calculate(Standard1080p, req);

        Assert.True(res.ShelfBoundsScreen.Bottom == Standard1080p.WorkingArea.Top + 4);
        Assert.Equal(Standard1080p.WorkingArea.Top, res.EdgeTriggerBoundsScreen.Top);
        Assert.Equal(4, res.EdgeTriggerBoundsScreen.Height);
    }

    [Fact]
    public void HighDpiScaleFactor_ScalesShelfAndWindowDimensions()
    {
        var hidpi = new MonitorGeometry(
            @"\\.\DISPLAY2",
            new IntRect(1920, 0, 3840, 2160),
            new IntRect(1920, 0, 3840, 2088),
            false,
            1.5);
        var req = new DockPlacementRequest(DockEdges.Top, DockAlignments.Center, 0, 6, 8, 400, 70, 40, 100, false);
        var res = DockLayoutCalculator.Calculate(hidpi, req);

        Assert.Equal(600, res.ShelfBoundsScreen.Width);
        Assert.Equal(105, res.ShelfBoundsScreen.Height);
        Assert.True(res.ShelfBoundsScreen.Left >= 1920);
    }
}
