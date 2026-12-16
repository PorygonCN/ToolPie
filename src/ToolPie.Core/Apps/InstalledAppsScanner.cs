using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ToolPie.Core.Apps;

/// <summary>本机一个已安装程序（来自开始菜单快捷方式及其解析出的目标程序）。</summary>
public sealed class InstalledAppInfo
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
}

/// <summary>
/// 扫描本机已安装程序：枚举开始菜单快捷方式（当前用户 + 所有用户），
/// 用 lnk → 目标路径去重。供分组设置「从应用库选择」快捷添加，
/// 解决库里只剩记事本/计算器两个默认值、没有枚举机制的问题。
/// </summary>
public static class InstalledAppsScanner
{
    /// <summary>
    /// 扫描开始菜单 Programs 里的 .lnk。
    /// </summary>
    /// <param name="resolveTarget">解析 .lnk 的目标程序路径（去重与落库路径用）；
    /// 返回 null 时回退用 .lnk 自身路径。</param>
    /// <param name="programsRoots">开始菜单 Programs 根目录；传 null 用系统默认
    /// （当前用户优先，再合并所有用户，同一根目录去重）。</param>
    public static IReadOnlyList<InstalledAppInfo> Scan(
        Func<string, string?> resolveTarget,
        IEnumerable<string>? programsRoots = null)
    {
        ArgumentNullException.ThrowIfNull(resolveTarget);
        var roots = (programsRoots ?? StartMenuProgramsRoots()).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<InstalledAppInfo>();

        foreach (var root in roots)
        {
            IEnumerable<FileInfo> files;
            try
            {
                files = new DirectoryInfo(root).EnumerateFiles("*.lnk", SearchOption.AllDirectories);
            }
            catch
            {
                continue;   // 根目录不可读（权限/已移除）→ 跳过
            }

            foreach (var f in files)
            {
                string name;
                try { name = Path.GetFileNameWithoutExtension(f.Name).Trim(); }
                catch { continue; }
                if (name.Length == 0 || IsNoise(name)) continue;

                string? target;
                try { target = resolveTarget(f.FullName); }
                catch { continue; }

                var key = string.IsNullOrWhiteSpace(target) ? f.FullName : target;
                if (!seen.Add(key)) continue;   // 同一程序多个快捷方式 → 只留第一个

                items.Add(new InstalledAppInfo
                {
                    Name = name,
                    Path = string.IsNullOrWhiteSpace(target) ? f.FullName : target,
                });
            }
        }

        return items
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>开始菜单 Programs 目录：用户级在前（去重时先扫的胜出），再合并所有用户级。</summary>
    public static List<string> StartMenuProgramsRoots()
    {
        var roots = new List<string>();
        var user = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu);
        if (!string.IsNullOrWhiteSpace(user)) roots.Add(user);
        if (!string.IsNullOrWhiteSpace(common)) roots.Add(common);

        return roots
            .Select(r => Path.Combine(r, "Programs"))
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>过滤噪音入口：卸载器 / 帮助 / 说明…… 减少「从应用库」下拉里的无用项。</summary>
    public static bool IsNoise(string name)
        => name.Contains("卸载", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Uninst", StringComparison.OrdinalIgnoreCase)
        || name.Contains("帮助", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Help", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Support", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Documentation", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Visit", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("官网", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Get ", StringComparison.OrdinalIgnoreCase);
}