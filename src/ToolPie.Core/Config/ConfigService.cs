using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ToolPie.Config;

/// <summary>
/// 配置读写：JSONC（支持注释与尾逗号）、首次运行生成默认值、原子写 + 备份。
/// </summary>
public sealed class ConfigService
{
    public static string ConfigDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToolPie");

    public static string WindowFile => Path.Combine(ConfigDir, "window.json");
    public static string AppsFile => Path.Combine(ConfigDir, "apps.json");
    public static string CanvasFile => Path.Combine(ConfigDir, "canvas.json");

    private static readonly JsonSerializerOptions Read = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private static readonly JsonSerializerOptions Write = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public WindowConfig Window { get; private set; } = new();
    public AppsConfig Apps { get; private set; } = new();
    public CanvasFile Canvas { get; private set; } = new();

    public static ConfigService Load()
    {
        Directory.CreateDirectory(ConfigDir);
        var svc = new ConfigService
        {
            Window = LoadOrCreate(WindowFile, DefaultWindowConfig, WindowHeader),
            Apps = LoadOrCreate(AppsFile, DefaultAppsConfig, AppsHeader),
            Canvas = LoadOrCreate(CanvasFile, DefaultCanvasConfig, CanvasHeader),
        };
        return svc;
    }

    private static T LoadOrCreate<T>(string file, Func<T> factory, string header) where T : class
    {
        if (!File.Exists(file))
        {
            var def = factory();
            WriteAtomic(file, def, header);
            return def;
        }

        try
        {
            var json = File.ReadAllText(file);
            return JsonSerializer.Deserialize<T>(json, Read) ?? factory();
        }
        catch (JsonException ex)
        {
            // 解析失败：保留坏文件，返回默认值，避免崩溃/白屏
            try
            {
                File.Copy(file, file + ".bad", true);
            }
            catch { /* 忽略 */ }

            System.Diagnostics.Debug.WriteLine($"配置解析失败 {file}: {ex.Message}");
            return factory();
        }
    }

    public void Save<T>(string file, T value, string? header = null) where T : class
        => WriteAtomic(file, value, header);

    /// <summary>放弃内存改动：从盘上重读全部三个配置，替换到同一实例（引用不动，各持有方自然生效）。</summary>
    public void Reload()
    {
        var fresh = Load();
        Window = fresh.Window;
        Apps = fresh.Apps;
        Canvas = fresh.Canvas;
    }

    /// <summary>原子写：先 .tmp，成功后再备份旧版并替换。</summary>
    public static void WriteAtomic<T>(string file, T value, string? header) where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        var json = JsonSerializer.Serialize(value, Write);
        if (!string.IsNullOrEmpty(header))
            json = header + "\n" + json;

        File.WriteAllText(tmp, json);

        try
        {
            if (File.Exists(file)) File.Copy(file, file + ".bak", true);
        }
        catch { /* 忽略 */ }

        File.Move(tmp, file, true);
    }

    private const string WindowHeader =
        "// ToolPie 窗口与交互配置（支持 // 注释，保存后自动生效）";

    private const string AppsHeader =
        "// 应用库：path 支持 .exe 或 .lnk；icon 留空则自动提取";

    private const string CanvasHeader =
        "// 画布布局：位置与尺寸一律以「格子数」表达";

    private static WindowConfig DefaultWindowConfig() => new();

    private static AppsConfig DefaultAppsConfig() => new()
    {
        Apps =
        {
            new AppEntry { Id = "notepad", Name = "记事本", Path = "C:/Windows/notepad.exe" },
            new AppEntry { Id = "calc", Name = "计算器", Path = "C:/Windows/system32/calc.exe" },
        },
    };

    private static CanvasFile DefaultCanvasConfig() => new()
    {
        Widgets =
        {
            new WidgetInstance { Id = "w1", Type = "launcher", Col = 0, Row = 0, ColSpan = 5, RowSpan = 3, Apps = { "notepad", "calc" } },
            new WidgetInstance { Id = "w2", Type = "launcher", Col = 5, Row = 0, ColSpan = 1, RowSpan = 1, Apps = { "calc" } },
        },
    };
}
