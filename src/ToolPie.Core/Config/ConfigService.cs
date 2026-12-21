using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ToolPie.Core.Apps;

namespace ToolPie.Config;

/// <summary>
/// 配置读写：三合一单文件 JSONC（支持注释与尾逗号）、首次运行生成默认值、
/// 旧版 window.json/apps.json/canvas.json 自动迁并为 toolpie.json、原子写 + 备份。
/// </summary>
public sealed class ConfigService
{
    public static string ConfigDir => AppPaths.ConfigDir;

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
    public WidgetStyleConfig Widget => _root.Widget;
    public AppsConfig Apps => _root.Apps;
    public CanvasFile Canvas => _root.Canvas;

    public static ConfigService Load()
    {
        Directory.CreateDirectory(ConfigDir);
        var svc = new ConfigService();
        if (!File.Exists(ConfigFile))
        {
            // 首次运行：优先迁并旧的三文件，否则生成默认值（自动收桌面图标，无图标才退回内嵌 demo）
            svc._root = TryMigrateLegacy() ?? AutomaticDefaultRoot();
            WriteAtomic(ConfigFile, svc._root, Header);
        }
        else
        {
            svc._root = LoadRoot(ConfigFile) ?? DefaultRoot();
        }
        return svc;
    }

    /// <summary>纯反序列化（不写盘、不备份），供 ConfigValidator 与热加载预校验复用。
    /// 反序列化前先做一次结构迁移，保证旧版 Window.Widget 平铺结构落到新顶层 Widget 分组。</summary>
    public static ToolPieConfig? Deserialize(string json)
        => JsonSerializer.Deserialize<ToolPieConfig>(NormalizeStructure(json), Read);

    private static ToolPieConfig? LoadRoot(string file)
    {
        try
        {
            var json = File.ReadAllText(file);
            if (string.IsNullOrWhiteSpace(json))
            {
                // 文件被清空：自动恢复默认并写回（热加载时同样生效，用户看到的文件即为默认）
                var restored = AutomaticDefaultRoot();
                WriteAtomic(file, restored, Header);
                return restored;
            }
            var normalized = NormalizeStructure(json);
            if (!string.Equals(normalized, json, StringComparison.Ordinal))
            {
                // 旧结构（Window.Widget 平铺）→ 迁移为顶层 Widget 分组，并把新结构写回盘（保留 .bak）
                WriteRaw(file, Header + "\n" + normalized);
            }
            return Deserialize(normalized);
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

        var defaults = DefaultRoot();
        var cfg = new ToolPieConfig
        {
            Window = ReadAny<WindowConfig>(Path.Combine(ConfigDir, oldWindow)) ?? new WindowConfig(),
            Apps = ReadAny<AppsConfig>(Path.Combine(ConfigDir, oldApps)) ?? defaults.Apps,
            Canvas = ReadAny<CanvasFile>(Path.Combine(ConfigDir, oldCanvas)) ?? defaults.Canvas,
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

    // ==================== 结构迁移：Window.Widget 平铺 → 顶层 Widget 分组 ====================
    // 旧版把分组样式（31 个平铺字段）埋在 window.widget 下，与设置窗口「组件设置」分组错位。
    // 新版把 widget 提为顶层节点并拆成 frame/layout/cell/header/hover 五个子段：
    // 配置文件结构从此与设置窗口分组一一对应（见 Models.ToolPieConfig 注释）。

    /// <summary>旧平铺字段 →（新分组, 新字段名）。</summary>
    private static readonly (string Old, string Group, string New)[] WidgetFieldMap =
    {
        // 分组外观
        ("ShowBorder", "Frame", "ShowBorder"),
        ("BorderColor", "Frame", "BorderColor"),
        ("BorderOpacity", "Frame", "BorderOpacity"),
        ("BorderThickness", "Frame", "BorderThickness"),
        ("Background", "Frame", "Background"),
        ("BackgroundOpacity", "Frame", "BackgroundOpacity"),
        ("Glow", "Frame", "Glow"),
        ("GlowColor", "Frame", "GlowColor"),
        ("GlowOpacity", "Frame", "GlowOpacity"),
        ("GlowThickness", "Frame", "GlowThickness"),
        ("CornerRadius", "Frame", "CornerRadius"),
        // 布局边距
        ("BoxMargin", "Layout", "BoxMargin"),
        ("BoxPadding", "Layout", "BoxPadding"),
        ("CellSpacing", "Layout", "CellSpacing"),
        // 内部程序
        ("CellShowBorder", "Cell", "ShowBorder"),
        ("CellBorderColor", "Cell", "BorderColor"),
        ("CellBorderOpacity", "Cell", "BorderOpacity"),
        ("CellBackground", "Cell", "Background"),
        ("CellBackgroundOpacity", "Cell", "BackgroundOpacity"),
        ("CellShowLabel", "Cell", "ShowLabel"),
        ("CellLabelHeightRatio", "Cell", "LabelHeightRatio"),
        ("CellLabelFontRatio", "Cell", "LabelFontRatio"),
        ("CellHoverTooltip", "Cell", "HoverTooltip"),
        ("CellSpanX", "Cell", "SpanX"),
        ("CellSpanY", "Cell", "SpanY"),
        // 分组 header
        ("ShowHeader", "Header", "Show"),
        ("HeaderHeight", "Header", "Height"),
        ("HeaderFontSize", "Header", "FontSize"),
        // 悬停
        ("HoverAnimation", "Hover", "Animation"),
        ("HoverBorderColor", "Hover", "BorderColor"),
        ("HoverBorderOpacity", "Hover", "BorderOpacity"),
        ("HoverBackground", "Hover", "Background"),
        ("HoverBackgroundOpacity", "Hover", "BackgroundOpacity"),
    };

    /// <summary>
    /// 结构迁移：旧版 window.widget 平铺 → 顶层 widget 分组（键名大小写不敏感）。
    /// 已是新结构 / 无 widget 节点 / 解析失败时原样返回，交由反序列化与校验层照常处理。
    /// </summary>
    public static string NormalizeStructure(string json)
    {
        try
        {
            if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                }) is not JsonObject root) return json;

            var window = FindObject(root, "Window");
            if (window == null) return json;
            var old = FindObject(window, "Widget");
            if (old == null) return json;   // 已是新结构（顶层 widget 由反序列化落模型）

            var widget = new JsonObject();
            foreach (var group in new[] { "Frame", "Layout", "Cell", "Header", "Hover" })
                widget[group] = new JsonObject();

            foreach (var f in WidgetFieldMap)
            {
                var value = FindValue(old, f.Old);
                if (value == null || widget[f.Group] is not JsonObject target) continue;
                target[f.New] = value.DeepClone();
            }

            // 移除 window 下的旧 widget 节点（用户手改时键名大小写可能不同）
            var oldKeys = new List<string>();
            foreach (var kv in window) oldKeys.Add(kv.Key);
            foreach (var key in oldKeys)
                if (string.Equals(key, "Widget", StringComparison.OrdinalIgnoreCase))
                    window.Remove(key);
            root["Widget"] = widget;
            return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return json;   // 解析失败原样返回（保持原有报错路径）
        }
    }

    /// <summary>大小写不敏感取子对象（用户手改配置时键名大小写可能不同）。</summary>
    private static JsonObject? FindObject(JsonObject obj, string key)
    {
        foreach (var kv in obj)
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                return kv.Value as JsonObject;
        return null;
    }

    /// <summary>大小写不敏感取值。</summary>
    private static JsonNode? FindValue(JsonObject obj, string key)
    {
        foreach (var kv in obj)
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        return null;
    }

    /// <summary>整体保存到单文件 toolpie.json（设置页「保存」与画布拖拽落盘共用）。</summary>
    public static void SaveAll(WindowConfig window, WidgetStyleConfig widget, AppsConfig apps, CanvasFile canvas)
        => WriteAtomic(ConfigFile,
            new ToolPieConfig { Window = window, Widget = widget, Apps = apps, Canvas = canvas }, Header);

    /// <summary>恢复默认并整体写盘（设置页「恢复默认」用）：
    /// 自动收桌面图标为分组；若桌面无图标则写回内嵌 demo。旧配置自动备份到 toolpie.json.bak。</summary>
    public static void ResetToDefault()
        => WriteAtomic(ConfigFile, AutomaticDefaultRoot(), Header);

    /// <summary>放弃内存改动：从盘上重读配置，替换到同一实例（引用不动，各持有方自然生效）。</summary>
    public void Reload()
    {
        var fresh = Load();
        _root = fresh._root;
    }

    /// <summary>原子写：先 .tmp，成功后再备份旧版并替换。</summary>
    public static void WriteAtomic<T>(string file, T value, string? header) where T : class
    {
        var json = JsonSerializer.Serialize(value, Write);
        if (!string.IsNullOrEmpty(header))
            json = header + "\n" + json;
        WriteAtomicText(file, json);
    }

    /// <summary>
    /// 以原始文本原子写盘（结构迁移专用：迁移后的 JSON 已是新文件内容，不再走泛型序列化，
    /// 避免把 JSON 文本整体当字符串再包一层引号转义）。
    /// </summary>
    private static void WriteRaw(string file, string text) => WriteAtomicText(file, text);

    /// <summary>先 .tmp 落盘，成功后再备份旧版并替换（两个写路径共用的原子换盘）。</summary>
    private static void WriteAtomicText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, text);
        try
        {
            if (File.Exists(file)) File.Copy(file, file + ".bak", true);
        }
        catch { /* 忽略 */ }
        File.Move(tmp, file, true);
    }

    private const string Header =
        "// ToolPie 全部配置（三合一：程序设置 Window + 组件设置 Widget/Apps/Canvas，支持 // 注释，保存后自动生效）";

    /// <summary>默认配置嵌入资源（源码里 src/ToolPie.Core/Config/toolpie.default.jsonc，随程序集嵌入）。</summary>
    private const string DefaultJsonResource = "ToolPie.Core.Config.toolpie.default.jsonc";

    /// <summary>
    /// 默认配置（首次运行生成 / 「恢复默认」用）。事实源是源码里内嵌的 toolpie.default.jsonc
    /// (JSONC)，fork / 二次开发改那个文件即可调整默认值，无需改 C#。
    /// 仅当资源缺失或解析失败时才退回 <see cref="FallbackDefaultRoot"/>，保证极端情况下不崩溃。
    /// </summary>
    public static ToolPieConfig DefaultRoot()
    {
        try
        {
            using var stream = typeof(ConfigService).Assembly.GetManifestResourceStream(DefaultJsonResource);
            if (stream != null)
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd();
                if (Deserialize(json) is { } root) return root;
            }
        }
        catch
        {
            // 嵌入资源异常 → 用 C# 兜底默认（仅极端情况触发）
        }
        return FallbackDefaultRoot();
    }

    private static ToolPieConfig FallbackDefaultRoot() => new()
    {
        Window = new WindowConfig
        {
            Overlay = new OverlayConfig
            {
                // demo：默认开启淡网格，直接展示「格子边长」锚点网格与四边等距的边界对齐；
                // 版本号角标关掉，让首次打开的界面干净一点。
                ShowGridLines = true,
                ShowVersion = false,
            },
        },
        Widget = new WidgetStyleConfig(),
        Apps = FallbackAppsConfig(),
        Canvas = FallbackCanvasConfig(),
    };

    /// <summary>
    /// 自动默认配置（首次运行生成 / 文件被清空自愈 / 「恢复默认」共用）：先扫桌面图标，
    /// 有可用图标 → 把它们分组进应用库与画布（Window/Widget 样式仍取内嵌 JSONC 的默认值）；
    /// 桌面无图标或扫描异常 → 退回内嵌 demo（固定系统程序 + 待办示例）。
    /// </summary>
    public static ToolPieConfig AutomaticDefaultRoot()
    {
        var icons = DesktopScanner.Scan();
        if (icons.Count == 0) return DefaultRoot();

        var root = DefaultRoot();
        (root.Apps, root.Canvas) = DesktopDefaultLayout.Build(icons);
        return root;
    }

    /// <summary>demo 应用库：挑 Windows 全系默认存在的系统程序（不依赖特定软件的安装路径），
    /// 装完即有点亮图标的完整分组可看；图标由 Shell 提取，无需额外配置。</summary>
    private static AppsConfig FallbackAppsConfig() => new()
    {
        Apps =
        {
            new AppEntry { Id = "notepad", Name = "记事本", Path = "C:/Windows/notepad.exe" },
            new AppEntry { Id = "calc", Name = "计算器", Path = "C:/Windows/system32/calc.exe" },
            new AppEntry { Id = "mspaint", Name = "画图", Path = "C:/Windows/system32/mspaint.exe" },
            new AppEntry { Id = "explorer", Name = "文件资源管理器", Path = "C:/Windows/explorer.exe" },
            new AppEntry { Id = "taskmgr", Name = "任务管理器", Path = "C:/Windows/system32/Taskmgr.exe" },
            new AppEntry { Id = "control", Name = "控制面板", Path = "C:/Windows/system32/control.exe" },
            new AppEntry { Id = "winver", Name = "系统信息", Path = "C:/Windows/system32/winver.exe" },
            new AppEntry { Id = "charmap", Name = "字符映射表", Path = "C:/Windows/system32/charmap.exe" },
        },
    };

    /// <summary>demo 画布：一键展示三种组件（两组应用分组 + 待办面板）。
    /// 布局自洽（不重叠、引用都在应用库、容量足够）且小屏也放得下（≤8 列 × ≤4 行），
    /// 大屏（FHD 默认 cellSize=64 → 30×17）右侧与下方留白，提示用户自己加组件。</summary>
    private static CanvasFile FallbackCanvasConfig() => new()
    {
        Widgets =
        {
            new WidgetInstance
            {
                Id = "w1", Type = "apps", Title = "常用程序",
                Col = 0, Row = 0, ColSpan = 4, RowSpan = 2,
                IconSpan = 1,
                Apps = { "notepad", "calc", "mspaint", "explorer" },
            },
            new WidgetInstance
            {
                Id = "w2", Type = "apps", Title = "系统工具",
                Col = 0, Row = 2, ColSpan = 4, RowSpan = 2,
                IconSpan = 1,
                Apps = { "taskmgr", "control", "winver", "charmap" },
            },
            new WidgetInstance
            {
                Id = "w3", Type = "todo", Title = "待办清单",
                Col = 4, Row = 0, ColSpan = 4, RowSpan = 4,
                Todos =
                {
                    new TodoEntry { Text = "拖动分组空白处移动，右下角手柄调整大小", Done = false },
                    new TodoEntry { Text = "右键画布空白处，添加新的分组 / 待办", Done = false },
                    new TodoEntry { Text = "勾选即完成（这是已完成的示例）", Done = true },
                },
            },
        },
    };
}