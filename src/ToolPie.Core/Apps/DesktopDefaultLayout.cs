using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ToolPie.Config;

namespace ToolPie.Core.Apps;

/// <summary>
/// 「首次运行默认」的桌面图标 → 应用库 + 画布布局构建。
/// 纯函数（输入 AppEntry 列表、输出 AppsConfig/CanvasFile），不碰磁盘 —— 便于单测。
///
/// 布局：每 8 个图标一组（分组 4 列 × 2 行、IconSpan=1 → 恰好 8 格，容量校验必过），
/// 12 列画布每行放 3 组；图标足够多（≤2 组 = ≤16 个）时右侧补一块待办引导面板，
/// 超过 16 个则画布全是桌面分组（不稀释真实内容）。
/// </summary>
public static class DesktopDefaultLayout
{
    private const int IconsPerGroup = 8;
    private const int GroupsPerRow = 3;      // 12 列 / 4 列一组
    private const int GroupCols = 4;
    private const int GroupRows = 2;

    /// <summary>把扫描出的桌面图标转成应用库 + 画布布局。返回 true 表示生成了内容。</summary>
    public static (AppsConfig Apps, CanvasFile Canvas) Build(IReadOnlyList<AppEntry> icons)
    {
        var apps = new AppsConfig();
        var ids = new List<string>();

        foreach (var icon in icons.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = UniqueId(ids, icon.Name);
            ids.Add(id);
            apps.Apps.Add(new AppEntry
            {
                Id = id,
                Name = icon.Name,
                Path = icon.Path,
            });
        }

        var widgets = new List<WidgetInstance>();
        var groupCount = Math.Max(1, (apps.Apps.Count + IconsPerGroup - 1) / IconsPerGroup);

        for (var g = 0; g < groupCount; g++)
        {
            var groupIds = apps.Apps
                .Skip(g * IconsPerGroup)
                .Take(IconsPerGroup)
                .Select(a => a.Id)
                .ToList();

            widgets.Add(new WidgetInstance
            {
                Id = $"w{g + 1}",
                Type = "apps",
                Title = g == 0 ? "我的桌面" : $"我的桌面 {g + 1}",
                IconSpan = 1,
                Col = (g % GroupsPerRow) * GroupCols,
                Row = (g / GroupsPerRow) * GroupRows,
                ColSpan = GroupCols,
                RowSpan = GroupRows,
                Apps = groupIds,
            });

            // 每组容量正好 8 个（4×2 / 1×1），校验器 Capacity = 8 → 一定通过
        }

        // 右侧空位放待办引导面板：仅当第一行没塞满 3 组（≤2 组 = ≤16 个图标）时才有空位
        if (groupCount <= 2)
        {
            widgets.Add(new WidgetInstance
            {
                Id = "w-todo",
                Type = "todo",
                Title = "待办清单",
                IconSpan = 0,
                Col = 8,
                Row = 0,
                ColSpan = 4,
                RowSpan = 4,
                Todos =
                {
                    new TodoEntry { Text = "拖动分组空白处移动，右下角手柄调整大小", Done = false },
                    new TodoEntry { Text = "右键画布空白处，添加新的分组 / 待办", Done = false },
                    new TodoEntry { Text = "勾选即完成（这是已完成的示例）", Done = true },
                },
            });
        }

        return (apps, new CanvasFile { Widgets = widgets });
    }

    /// <summary>从名字生成稳定 slug 作为应用 Id（a-z0-9，空格/符号折叠为 -），冲突时追加 -2/-3…。
    /// 全非 ASCII 名（如纯中文）回退 "app" 前缀，保证不落空。</summary>
    internal static string UniqueId(List<string> existing, string name)
    {
        var slug = new StringBuilder();
        var hadDash = false;
        foreach (var ch in name.ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                slug.Append(ch);
                hadDash = false;
            }
            else if (slug.Length > 0 && !hadDash)
            {
                slug.Append('-');
                hadDash = true;
            }
        }
        var baseId = slug.ToString().Trim('-');
        if (baseId.Length == 0) baseId = "app";

        var id = baseId;
        var n = 2;
        while (existing.Contains(id, StringComparer.OrdinalIgnoreCase))
            id = $"{baseId}-{n++}";
        return id;
    }
}