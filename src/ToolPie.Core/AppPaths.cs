using System;
using System.IO;

namespace ToolPie;

/// <summary>
/// 数据根目录。同一套源码两种形态，由构建期常量区分（build-single.ps1 -Portable 注入 PORTABLE）：
/// 常规安装（MSI / 目录部署）：配置落 %APPDATA%\ToolPie，日志/图标缓存落 %LOCALAPPDATA%\ToolPie；
/// 绿色便携版（打包进 exe 的硬编码）：「所有产生的文件都放到当前所在文件夹」——
/// 外层启动器与数据同根，内层程序被解压到 <根>\app\&lt;哈希&gt; 两层之下，数据上溯两级写回 <根>。
/// </summary>
public static class AppPaths
{
#if PORTABLE
    private const bool Portable = true;
#else
    private const bool Portable = false;
#endif

    public static bool IsPortable => Portable;

    /// <summary>便携根目录 = 外层 exe 所在文件夹（内层程序从 <根>\app\<hash> 上溯两层得到）。</summary>
    public static string Root
    {
        get
        {
            // BASE_DIR = <根>\app\<hash>；两层 up 并绝对化/解开 .. 段后即 <根>
            return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));
        }
    }

    /// <summary>配置目录：便携 = 根目录（toolpie.json 直接放根），常规 = %APPDATA%\ToolPie。</summary>
    public static string ConfigDir => Portable
        ? Root
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToolPie");

    /// <summary>数据目录（日志 / 图标缓存 / 解压缓存）：便携 = 根目录，常规 = %LOCALAPPDATA%\ToolPie。</summary>
    public static string DataDir => Portable
        ? Root
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie");

    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string IconsDir => Path.Combine(DataDir, "icons");
    public static string CacheDir => Path.Combine(DataDir, "app");

#if PORTABLE
    /// <summary>便携断言提示（构造期常量，条件编译抹掉常规版逻辑）。</summary>
    public static string Describe() => "portable (files stay beside the exe)";
#else
    public static string Describe() => "installed (data under user profile)";
#endif
}