using System;
using System.Collections.Generic;
using ToolPie.Config;

namespace ToolPie.Core.Layout;

/// <summary>
/// 布局自检：只报告会影响「显示效果」的硬问题——
/// 分组小到放不下组件格、应用数量超过分组能容纳的数量（多出的不会被显示）。
/// 框尺寸不是组件格的整数倍导致的「余格」属于正常设计，不再报警。
/// </summary>
public static class LayoutValidator
{
    /// <summary>一个分组按当前组件格规格最多能放下多少个应用（超出的不会显示）。</summary>
    public static int Capacity(WidgetInstance w, WidgetStyleConfig style)
    {
        var (spanX, spanY) = style.IconSpanFor(w);
        var cols = Math.Max(1, w.ColSpan / spanX);
        var rows = Math.Max(1, w.RowSpan / spanY);
        return cols * rows;
    }

    /// <summary>两个分组在网格上是否重叠（含边缘相切不算重叠）。</summary>
    public static bool Overlaps(int col, int row, int spanX, int spanY, WidgetInstance other)
        => col < other.Col + other.ColSpan
           && col + spanX > other.Col
           && row < other.Row + other.RowSpan
           && row + spanY > other.Row;

    /// <summary>
    /// resize 收敛：左上角固定在 (col,row)，从想要的目标尺寸 (wantCols, wantRows) 收缩，
    /// 找「面积最大且不与其他分组重叠」的尺寸。缩小不会产生重叠，因此总是保留用户想要的更小尺寸。
    /// 返回 null 表示连 1×1 都放不下（布局已损坏，理论上不发生）。
    /// </summary>
    public static (int cols, int rows)? FitResizeSpan(
        int col, int row, int wantCols, int wantRows,
        IReadOnlyList<WidgetInstance> others, WidgetInstance self)
    {
        var bestCols = -1;
        var bestRows = -1;
        var bestArea = -1;
        for (var c = wantCols; c >= 1; c--)
        {
            for (var r = wantRows; r >= 1; r--)
            {
                var area = c * r;
                if (area <= bestArea) continue;
                if (others.Any(o => !ReferenceEquals(o, self) && Overlaps(col, row, c, r, o))) continue;
                bestArea = area;
                bestCols = c;
                bestRows = r;
            }
        }
        return bestCols < 0 ? null : (bestCols, bestRows);
    }

    public static List<string> Validate(
        IReadOnlyList<WidgetInstance> widgets,
        WidgetStyleConfig style,
        AppsConfig? apps = null)
    {
        var issues = new List<string>();

        foreach (var w in widgets)
        {
            if (w.Type is "todo" or "file") continue;   // 待办面板 / 文件窗没有应用格，不走应用容量校验

            var (spanX, spanY) = style.IconSpanFor(w);
            if (w.ColSpan < spanX || w.RowSpan < spanY)
            {
                issues.Add($"分组「{w.Id}」只有 {w.ColSpan}×{w.RowSpan} 格，放不下一个 {spanX}×{spanY} 格的应用格子");
                continue;
            }

            var cols = Math.Max(1, w.ColSpan / spanX);
            var rows = Math.Max(1, w.RowSpan / spanY);
            var capacity = cols * rows;
            var count = w.Apps?.Count ?? 0;

            if (count > capacity)
                issues.Add($"分组「{w.Id}」挂了 {count} 个应用，但只放得下 {capacity} 个——多出的 {count - capacity} 个不会显示，请把框拉大或移除多余应用");
        }

        return issues;
    }
}