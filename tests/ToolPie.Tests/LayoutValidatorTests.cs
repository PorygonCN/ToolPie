using System.Collections.Generic;
using ToolPie.Config;
using ToolPie.Core.Layout;
using Xunit;

namespace ToolPie.Tests;

public class LayoutValidatorTests
{
    private static WidgetInstance Box(int col, int row, int cols, int rows, string id = "w")
        => new() { Id = id, Col = col, Row = row, ColSpan = cols, RowSpan = rows };

    [Fact]
    public void Resize_NoNeighbor_KeepsTarget()
    {
        // 初始 2×2 在 (0,0)，想放到 4×4，旁边没有别的东西 → 原样接受
        var self = Box(0, 0, 2, 2);
        var others = new List<WidgetInstance>();
        var fit = LayoutValidator.FitResizeSpan(0, 0, 4, 4, others, self);
        Assert.Equal((4, 4), fit);
    }

    [Fact]
    public void Resize_CompletelyBlocked_ShrinksBackToOriginal()
    {
        // 自己 2×2 在 (0,0)，右侧和下方都被邻居堵死 → 放大无解，回退原 2×2
        var self = Box(0, 0, 2, 2, "self");
        var right = Box(2, 0, 4, 4, "right");
        var below = Box(0, 2, 4, 4, "below");
        var fit = LayoutValidator.FitResizeSpan(0, 0, 4, 4, new List<WidgetInstance> { right, below }, self);
        Assert.Equal((2, 2), fit);
    }

    [Fact]
    public void Resize_OneDirectionBlocked_GrowsTheOther()
    {
        // 自己 1×1 在 (0,0)，右侧整片被占。横向只能 1 格，纵向还能长 → (1,3) 面积最大且不重叠
        var self = Box(0, 0, 1, 1, "self");
        var other = Box(1, 0, 10, 10, "other");
        var fit = LayoutValidator.FitResizeSpan(0, 0, 4, 3, new List<WidgetInstance> { other }, self);
        Assert.Equal((1, 3), fit);
    }

    [Fact]
    public void Resize_Shrink_AlwaysAccepted()
    {
        // 缩小到 1×1，即使原本 4×4 旁边有邻居，缩小后更不可能重叠 → 直接保留 1×1
        var self = Box(0, 0, 4, 4, "self");
        var other = Box(2, 0, 4, 4, "other");
        var fit = LayoutValidator.FitResizeSpan(0, 0, 1, 1, new List<WidgetInstance> { other }, self);
        Assert.Equal((1, 1), fit);
    }

    [Fact]
    public void Resize_NeighborBelow_ShrinksRowsKeepsCols()
    {
        // 自己 2×2 在 (0,0)，下方 10 行处有邻居。想变成 5×8 不会碰到邻居 → 全保留
        var self = Box(0, 0, 2, 2, "self");
        var other = Box(0, 10, 2, 2, "other");
        var fit = LayoutValidator.FitResizeSpan(0, 0, 5, 8, new List<WidgetInstance> { other }, self);
        Assert.Equal((5, 8), fit);
    }

    [Fact]
    public void Overlaps_EdgeTouching_IsNotOverlap()
    {
        var a = Box(0, 0, 2, 2);
        Assert.False(LayoutValidator.Overlaps(2, 0, 2, 2, a));  // 右缘相切
        Assert.False(LayoutValidator.Overlaps(0, 2, 2, 2, a));  // 下缘相切
        Assert.True(LayoutValidator.Overlaps(1, 1, 2, 2, a));   // 中心压住
    }
}