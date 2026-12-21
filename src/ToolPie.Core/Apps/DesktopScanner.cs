using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ToolPie.Config;

namespace ToolPie.Core.Apps;

/// <summary>
/// 桌面图标扫描：枚举桌面上的 .lnk / .url（当前用户 + 所有用户两个桌面），
/// 供「首次运行默认配置」把用户自己的图标自动装进分组（而不是写死几个系统程序）。
/// 纯文件操作、无 COM 依赖、根目录可注入 —— 与 InstalledAppsScanner 同风格，可单测。
/// </summary>
public static class DesktopScanner
{
    /// <summary>
    /// 扫描桌面图标为应用库条目（Path = 快捷方式自身路径，AppLauncher 用 UseShellExecute 直接可启动；
    /// Id 留空，由布局构建器统一生成保证唯一）。
    /// </summary>
    /// <param name="desktopRoots">桌面根目录；传 null 用系统桌面目录（用户优先，再合并所有用户）。</param>
    public static List<AppEntry> Scan(IEnumerable<string>? desktopRoots = null)
    {
        var roots = (desktopRoots ?? DesktopRoots()).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<AppEntry>();

        foreach (var root in roots)
        {
            IEnumerable<FileInfo> files = Array.Empty<FileInfo>();
            try
            {
                var dir = new DirectoryInfo(root);
                if (!dir.Exists) continue;
                // 桌面图标只有一层：快捷方式直接摆盘面，不递归子文件夹
                foreach (var f in dir.EnumerateFiles())
                    if (IsDesktopShortcut(f.Name)) files = files.Append(f);
            }
            catch
            {
                continue;   // 目录不可读（权限/已移除）→ 跳过
            }

            foreach (var f in files)
            {
                string name;
                try { name = Path.GetFileNameWithoutExtension(f.Name).Trim(); }
                catch { continue; }
                if (name.Length == 0 || InstalledAppsScanner.IsNoise(name)) continue;

                // 合并桌面视图里同名快捷方式只显示一份：按显示名去重，用户级桌面（先扫）胜出
                if (!seen.Add(name)) continue;

                items.Add(new AppEntry
                {
                    Name = name,
                    Path = f.FullName,
                });
            }
        }

        return items
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>桌面图标是否是我们能带进应用库的快捷方式格式（.lnk 程序 / .url 网页链接）。</summary>
    public static bool IsDesktopShortcut(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".url", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>桌面根目录：用户桌面在前（去重时先扫的胜出），再合并所有用户桌面（公共）。</summary>
    public static List<string> DesktopRoots()
    {
        var roots = new List<string>();
        var user = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (!string.IsNullOrWhiteSpace(user)) roots.Add(user);
        if (!string.IsNullOrWhiteSpace(common)) roots.Add(common);
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}