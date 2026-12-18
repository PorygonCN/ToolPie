using System;
using System.IO;
using System.Text;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>
/// 开机自启：维护 HKCU\Software\Microsoft\Windows\CurrentVersion\Run 下的「ToolPie」值。
/// 配置键 Window.Behavior.AutoStart 是唯一事实源，启动 / 设置保存 / 配置热加载时同步到注册表；
/// 设置页与托盘右键菜单两条入口改的是同一份状态，保持同步。
/// </summary>
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ToolPie";

    /// <summary>
    /// 自启目标路径。优先取单文件启动器自身路径（launcher.path 标记，由 Launcher 释放内层时写入），
    /// 其次当前进程 —— 单文件模式下当前进程是解压到 %LOCALAPPDATA%\ToolPie\app\{hash} 的内层 exe，
    /// 其目录随 payload 哈希变化、更新后旧路径就失效了，所以必须指向外层启动器。
    /// </summary>
    public static string StartupTargetPath()
    {
        var marker = Path.Combine(AppContext.BaseDirectory, "launcher.path");
        try
        {
            if (File.Exists(marker))
            {
                var path = File.ReadAllText(marker).Trim();
                if (path.Length > 0) return path;
            }
        }
        catch { /* 标记损坏则回退当前进程 */ }

        return Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ToolPie.exe");
    }

    /// <summary>注册表里当前是否已注册自启（读实际状态，失败按关闭处理）。</summary>
    public static bool IsEnabled()
    {
        try
        {
            if (RegOpenKeyExW(HKEY_CURRENT_USER, RunKeyPath, 0, KEY_QUERY_VALUE, out var key) != ERROR_SUCCESS)
                return false;
            try
            {
                var (ok, text) = ReadValue(key);
                return ok && text.Length > 0;
            }
            finally
            {
                RegCloseKey(key);
            }
        }
        catch { return false; }
    }

    /// <summary>把期望状态同步到注册表，返回同步后的实际状态（写入失败时与期望不一致）。</summary>
    public static bool Sync(bool enabled)
    {
        try
        {
            if (IsEnabled() == enabled) return enabled; // 值已正确：不产生无谓写
            SetEnabled(enabled);
        }
        catch { /* 写失败按关闭处理 */ }
        return IsEnabled();
    }

    /// <summary>写入（自启）或删除（不自启）Run 值；成功返回 true，异常/失败返回 false。</summary>
    public static bool SetEnabled(bool enabled)
    {
        try
        {
            if (RegOpenKeyExW(HKEY_CURRENT_USER, RunKeyPath, 0, KEY_SET_VALUE, out var key) != ERROR_SUCCESS)
                return false;
            try
            {
                if (enabled)
                {
                    var bytes = Encoding.Unicode.GetBytes("\"" + StartupTargetPath() + "\"\0");
                    return RegSetValueExW(key, ValueName, 0, REG_SZ, bytes, bytes.Length) == ERROR_SUCCESS;
                }

                // 值本来就不存在也算关闭成功（ERROR_FILE_NOT_FOUND）
                var rc = RegDeleteValueW(key, ValueName);
                return rc == ERROR_SUCCESS || rc == ERROR_FILE_NOT_FOUND;
            }
            finally
            {
                RegCloseKey(key);
            }
        }
        catch { return false; }
    }

    /// <summary>读 Run 值；不存在/读失败返回 (false, "")。</summary>
    private static (bool ok, string text) ReadValue(IntPtr key)
    {
        var size = 0;
        if (RegQueryValueExW(key, ValueName, IntPtr.Zero, out _, null, ref size) != ERROR_SUCCESS)
            return (false, "");
        if (size <= 0) return (true, "");

        var buf = new byte[size];
        if (RegQueryValueExW(key, ValueName, IntPtr.Zero, out _, buf, ref size) != ERROR_SUCCESS)
            return (false, "");

        var text = Encoding.Unicode.GetString(buf).TrimEnd('\0');
        return (true, text.Trim('"'));
    }
}