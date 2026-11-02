using System;
using System.Collections.Generic;
using ToolPie.Config;

namespace ToolPie.Core.Layout;

/// <summary>
/// 布局自检：按「单个组件占几格」计算每个程序框的实际排布，
/// 找出放不下、装不满、组件比框还大这几类不匹配。
/// </summary>
public static class LayoutValidator
{
    public static List<string> Validate(
        IReadOnlyList<WidgetInstance> widgets,
        WidgetStyleConfig style,
        AppsConfig? apps = null)
    {
        var spanX = Math.Max(1, (int)Math.Round(style.CellSpanX));
        var spanY = Math.Max(1, (int)Math.Round(style.CellSpanY));
        var issues = new List<string>();

        foreach (var w in widgets)
        {
            var cols = Math.Max(1, w.ColSpan / spanX);
            var rows = Math.Max(1, w.RowSpan / spanY);
            var capacity = cols * rows;
            var count = w.Apps?.Count ?? 0;

            if (w.ColSpan < spanX || w.RowSpan < spanY)
            {
                issues.Add($"'{w.Id}' 框只有 {w.ColSpan}×{w.RowSpan} 格，放不下一个 {spanX}×{spanY} 格的组件（组件会撑破框）");
                continue;
            }

            var wasteX = w.ColSpan - cols * spanX;
            var wasteY = w.RowSpan - rows * spanY;

            if (wasteX > 0 || wasteY > 0)
                issues.Add($"'{w.Id}' {w.ColSpan}×{w.RowSpan} 格：按 {spanX}×{spanY} 排 {cols}×{rows} 个（容量 {capacity}），右侧余 {wasteX} 格、下方余 {wasteY} 格没用上");

            if (count > capacity)
                issues.Add($"'{w.Id}' 挂了 {count} 个应用，但只放得下 {capacity} 个（多出来的 {count - capacity} 个不会被显示）");
        }

        return issues;
    }
}
