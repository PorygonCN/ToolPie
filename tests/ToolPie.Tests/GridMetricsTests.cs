using ToolPie.Core.Layout;
using Xunit;

namespace ToolPie.Tests;

public class GridMetricsTests
{
    [Fact]
    public void FullHd_12Columns()
    {
        var m = GridMetrics.Compute(1920, 1080, 12, 120, "center");
        Assert.Equal(12, m.Columns);
        Assert.Equal(160, m.CellSize);
        Assert.Equal(0, m.PadLeft);
        Assert.Equal(6, m.Rows);
        Assert.Equal(60, m.PadTop);
    }

    [Fact]
    public void CellMinSize_ReducesColumns()
    {
        var m = GridMetrics.Compute(600, 500, 12, 120, "center");
        Assert.Equal(5, m.Columns);
        Assert.Equal(120, m.CellSize);
    }

    [Fact]
    public void LeftoverBecomesPadding()
    {
        var m = GridMetrics.Compute(1000, 500, 3, 10, "center");
        Assert.Equal(3, m.Columns);
        Assert.Equal(333, m.CellSize);
        Assert.Equal(0.5, m.PadLeft);
    }

    [Fact]
    public void PaddingModeLeft()
    {
        var m = GridMetrics.Compute(1000, 500, 3, 10, "left");
        Assert.Equal(0, m.PadLeft);
        Assert.Equal(0, m.PadTop);
    }

    [Fact]
    public void Fits()
    {
        var m = GridMetrics.Compute(1920, 1080, 12, 120, "center");
        Assert.True(m.Fits(0, 0, 5, 3));
        Assert.False(m.Fits(8, 0, 6, 2));
        Assert.False(m.Fits(0, 5, 2, 3));
    }

    [Fact]
    public void CoordinateMapping()
    {
        var m = GridMetrics.Compute(1920, 1080, 12, 120, "center");
        Assert.Equal(60, m.Top(0));
        Assert.Equal(160, m.Left(1));
        Assert.Equal(800, m.Width(5));
        Assert.Equal(480, m.Height(3));
    }

    [Fact]
    public void ClampsInvalidInput()
    {
        var m = GridMetrics.Compute(0, 0, 0, 0, "center");
        Assert.True(m.Columns >= 1);
        Assert.True(m.Rows >= 1);
    }
}
