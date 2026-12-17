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

    // ---- 格子边长驱动的动态计算（可设 cellSize → 反推行列数）----

    [Fact]
    public void FromCellSize_Fhd_12Columns()
    {
        // 160px 锚点：FHD=12 列、格子恰为 160
        var m = GridMetrics.ComputeFromCellSize(1920, 1080, 160, "center");
        Assert.Equal(12, m.Columns);
        Assert.Equal(160, m.CellSize);
    }

    [Fact]
    public void FromCellSize_4k_24Columns()
    {
        // 4K=24 列，与 FHD 同一套边长锚点：格子视觉大小一致
        var m = GridMetrics.ComputeFromCellSize(3840, 2160, 160, "center");
        Assert.Equal(24, m.Columns);
        Assert.Equal(160, m.CellSize);
    }

    [Fact]
    public void FromCellSize_LargerCell_ColumnsShrink()
    {
        // 边长加倍 → 列数减半；格子 ≥ 配置边长
        var m = GridMetrics.ComputeFromCellSize(1920, 1080, 320, "center");
        Assert.Equal(6, m.Columns);
        Assert.True(m.CellSize >= 320);
    }

    [Fact]
    public void FromCellSize_WithGap_CellConsistentAcrossResolutions()
    {
        // 有间距时格子略小于配置边长，但 FHD 与 4K 完全一致（视觉大小一致）
        var fhd = GridMetrics.ComputeFromCellSize(1920, 1080, 160, "center", 8);
        var uhd = GridMetrics.ComputeFromCellSize(3840, 2160, 160, "center", 8);
        Assert.Equal(fhd.CellSize, uhd.CellSize);
        Assert.Equal(12, fhd.Columns);
        Assert.Equal(24, uhd.Columns);
    }

    [Fact]
    public void FromCellSize_NarrowScreen_ClampsToAtLeast1()
    {
        var m = GridMetrics.ComputeFromCellSize(50, 50, 160, "center");
        Assert.True(m.Columns >= 1);
        Assert.True(m.Rows >= 1);
    }

    [Fact]
    public void FromCellSize_ClampsInvalidCellSize()
    {
        // 越界边长按内部范围夹回，不抛异常
        var m = GridMetrics.ComputeFromCellSize(1920, 1080, 9999, "center");
        Assert.True(m.CellSize > 0);
        Assert.True(m.Columns >= 1);
    }
}
