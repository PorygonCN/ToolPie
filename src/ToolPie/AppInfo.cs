using System.Reflection;

namespace ToolPie;

/// <summary>当前运行版本（取自身程序集信息，与项目文件 Version 保持一致）。</summary>
public static class AppInfo
{
    /// <summary>形如 "0.3.0" 的版本号，不带 v 前缀。</summary>
    public static string Version
    {
        get
        {
            var ver = Assembly.GetExecutingAssembly()
                          .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
                      ?? "0.0.0";
            // 去掉可能的 "+buildmetadata" 后缀
            var plus = ver.IndexOf('+');
            return plus > 0 ? ver[..plus] : ver;
        }
    }
}