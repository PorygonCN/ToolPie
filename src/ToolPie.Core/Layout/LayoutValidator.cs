using System;
using System.Collections.Generic;
using ToolPie.Config;

namespace ToolPie.Core.Layout;

/// <summary>
/// 布局自检：只报告会影响「显示效果」的硬问题——
/// 程序框小到放不下组件格、应用数量超过程序框能容纳的数量（多出的不会被显示）。
/// 框尺寸不是组件格的整数倍导致的「余格」属于正常设计，不再报警。
/// </summary>
public static class LayoutValidator
{
    /// <summary>一个程序框按当前组件格规格最多能放下多少个应用（超出的不会显示）。</summary>
    public static int Capacity(WidgetInstance w, WidgetStyleConfig style)
    {
        var spanX = Math.Max(1, (int)Math.Round(style.CellSpanX));
        var spanY = Math.Max(1, (int)Math.Round(style.CellSpanY));
        var cols = Math.Max(1, w.ColSpan / spanX);
        var rows = Math.Max(1, w.RowSpan / spanY);
        return cols * rows;
    }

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
            if (w.ColSpan < spanX || w.RowSpan < spanY)
            {
                issues.Add($"程序框「{w.Id}」只有 {w.ColSpan}×{w.RowSpan} 格，放不下一个 {spanX}×{spanY} 格的应用格子");
                continue;
            }

            var cols = Math.Max(1, w.ColSpan / spanX);
            var rows = Math.Max(1, w.RowSpan / spanY);
            var capacity = cols * rows;
            var count = w.Apps?.Count ?? 0;

            if (count > capacity)
                issues.Add($"程序框「{w.Id}」挂了 {count} 个应用，但只放得下 {capacity} 个——多出的 {count - capacity} 个不会显示，请把框拉大或移除多余应用");
        }

        return issues;
    }
}