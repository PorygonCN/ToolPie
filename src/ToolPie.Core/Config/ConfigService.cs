using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ToolPie.Config;

/// <summary>
/// 配置读写：三合一单文件 JSONC（支持注释与尾逗号）、首次运行生成默认值、
/// 旧版 window.json/apps.json/canvas.json 自动迁并为 toolpie.json、原子写 + 备份。
/// </summary>
public sealed class ConfigService
{
    public static string ConfigDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToolPie");

    /// <summary>三合一配置单文件（窗口/样式/行为 + 应用库 + 画布布局）。</summary>
    public static string ConfigFile => Path.Combine(ConfigDir, "toolpie.json");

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

    private ToolPieConfig _root = new();

    /// <summary>配置根对象（供校验器 / 需要整体传递的场景使用）。</summary>
    public ToolPieConfig Root => _root;

    public WindowConfig Window => _root.Window;
    public AppsConfig Apps => _root.Apps;
    public CanvasFile Canvas => _root.Canvas;

    public static ConfigService Load()
    {
        Directory.CreateDirectory(ConfigDir);
        var svc = new ConfigService();
        if (!File.Exists(ConfigFile))
        {
            // 首次运行：优先迁并旧的三文件，否则用默认值
            svc._root = TryMigrateLegacy() ?? DefaultRoot();
            WriteAtomic(ConfigFile, svc._root, Header);
        }
        else
        {
            svc._root = LoadRoot(ConfigFile) ?? DefaultRoot();
        }
        return svc;
    }

    /// <summary>纯反序列化（不写盘、不备份），供 ConfigValidator 与热加载预校验复用。</summary>
    public static ToolPieConfig? Deserialize(string json)
        => JsonSerializer.Deserialize<ToolPieConfig>(json, Read);

    private static ToolPieConfig? LoadRoot(string file)
    {
        try
        {
            var json = File.ReadAllText(file);
            if (string.IsNullOrWhiteSpace(json))
            {
                // 文件被清空：自动恢复默认主题并写回（热加载时同样生效，用户看到的文件即为默认）
                var restored = DefaultRoot();
                WriteAtomic(file, restored, Header);
                return restored;
            }
            return Deserialize(json);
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
            return null;
        }
    }

    /// <summary>
    /// 热加载专用：读取并完整校验配置，成功返回配置，失败返回错误列表。
    /// 与 Load() 的区别——失败时绝不写盘、不回退默认值、不动坏文件，由调用方保留当前有效配置。
    /// </summary>
    public static bool TryLoadForReload(out ConfigService? service, out List<string> errors)
    {
        service = null;
        errors = new List<string>();
        try
        {
            if (!File.Exists(ConfigFile))
            {
                errors.Add("配置文件不存在");
                return false;
            }
            var json = File.ReadAllText(ConfigFile);
            errors = ConfigValidator.ValidateJson(json);
            if (errors.Count > 0) return false;
            var root = Deserialize(json);
            if (root == null)
            {
                errors.Add("配置反序列化失败");
                return false;
            }
            service = new ConfigService { _root = root };
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"读取配置失败：{ex.Message}");
            return false;
        }
    }

    private static ToolPieConfig? TryMigrateLegacy()
    {
        const string oldWindow = "window.json";
        const string oldApps = "apps.json";
        const string oldCanvas = "canvas.json";

        if (!File.Exists(Path.Combine(ConfigDir, oldWindow)) &&
            !File.Exists(Path.Combine(ConfigDir, oldApps)) &&
            !File.Exists(Path.Combine(ConfigDir, oldCanvas)))
            return null;

        var cfg = new ToolPieConfig
        {
            Window = ReadAny<WindowConfig>(Path.Combine(ConfigDir, oldWindow)) ?? new WindowConfig(),
            Apps = ReadAny<AppsConfig>(Path.Combine(ConfigDir, oldApps)) ?? DefaultAppsConfig(),
            Canvas = ReadAny<CanvasFile>(Path.Combine(ConfigDir, oldCanvas)) ?? DefaultCanvasConfig(),
        };
        return cfg;
    }

    private static T? ReadAny<T>(string file) where T : class
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Read);
        }
        catch { return null; }
    }

    /// <summary>整体保存到单文件 toolpie.json（设置页「保存」与画布拖拽落盘共用）。</summary>
    public static void SaveAll(WindowConfig window, AppsConfig apps, CanvasFile canvas)
        => WriteAtomic(ConfigFile,
            new ToolPieConfig { Window = window, Apps = apps, Canvas = canvas }, Header);

    /// <summary>放弃内存改动：从盘上重读配置，替换到同一实例（引用不动，各持有方自然生效）。</summary>
    public void Reload()
    {
        var fresh = Load();
        _root = fresh._root;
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

    private const string Header =
        "// ToolPie 全部配置（三合一：窗口/样式/行为 + 应用库 + 画布布局，支持 // 注释，保存后自动生效）";

    private static ToolPieConfig DefaultRoot() => new()
    {
        Window = new WindowConfig(),
        Apps = DefaultAppsConfig(),
        Canvas = DefaultCanvasConfig(),
    };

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
            new WidgetInstance { Id = "w1", Title = "常用程序", Col = 0, Row = 0, ColSpan = 5, RowSpan = 3, Apps = { "notepad", "calc" } },
            new WidgetInstance { Id = "w2", Title = "工具", Col = 5, Row = 0, ColSpan = 1, RowSpan = 1, Apps = { "calc" } },
        },
    };
}