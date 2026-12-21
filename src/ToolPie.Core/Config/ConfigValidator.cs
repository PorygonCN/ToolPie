using System;
using System.Collections.Generic;
using ToolPie.Core.Keys;
using ToolPie.Core.Layout;

namespace ToolPie.Config;

/// <summary>
/// 配置校验：保存前 / 热加载前统一走这里，只有零错误的配置才允许落盘或应用。
/// 覆盖 JSON 反序列化、热键语法、颜色格式、数值范围、布局容量。
/// </summary>
public static class ConfigValidator
{
    /// <summary>验证 JSON 文本：解析失败直接返回错误，不做任何文件写入。</summary>
    public static List<string> ValidateJson(string json)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("配置文件为空");
            return errors;
        }

        try
        {
            var cfg = ConfigService.Deserialize(json);
            if (cfg == null)
            {
                errors.Add("配置文件不是有效的 ToolPie 配置（根节点缺失或类型错误）");
                return errors;
            }
            errors.AddRange(Validate(cfg));
        }
        catch (System.Text.Json.JsonException ex)
        {
            errors.Add($"JSON 语法错误：{ex.Message}");
        }
        return errors;
    }

    /// <summary>验证已反序列化的配置对象（语义 + 布局）。</summary>
    public static List<string> Validate(ToolPieConfig cfg)
    {
        var errors = new List<string>();

        // 基本结构
        var window = cfg.Window;
        var apps = cfg.Apps;
        var canvas = cfg.Canvas;
        if (window == null) errors.Add("缺少 window 配置段");
        if (apps == null) errors.Add("缺少 apps 配置段");
        if (canvas == null) errors.Add("缺少 canvas 配置段");
        if (errors.Count > 0) return errors;

        // 热键
        var hotkey = window!.Hotkey;
        if (!HotkeyParser.TryParse(hotkey?.Primary, out _, out _))
            errors.Add($"主热键格式无效：{hotkey?.Primary}");
        if (!string.IsNullOrWhiteSpace(hotkey?.Backup) &&
            !HotkeyParser.TryParse(hotkey!.Backup, out _, out _))
            errors.Add($"备用热键格式无效：{hotkey.Backup}");

        // 数值范围
        var cv = window.Canvas;
        if (cv != null)
        {
            if (cv.Columns < 1 || cv.Columns > 200) errors.Add($"canvas.columns 超出范围（1-200）：{cv.Columns}");
            if (cv.CellSize < 40 || cv.CellSize > 400) errors.Add($"canvas.cellSize 超出范围（40-400）：{cv.CellSize}");
        }
        var ws = cfg.Widget;
        if (ws?.Header != null)
        {
            if (ws.Header.Height < 10 || ws.Header.Height > 200) errors.Add($"widget.header.height 超出范围（10-200）：{ws.Header.Height}");
            if (ws.Header.FontSize < 8 || ws.Header.FontSize > 40) errors.Add($"widget.header.fontSize 超出范围（8-40）：{ws.Header.FontSize}");
        }
        foreach (var w in canvas!.Widgets ?? new List<WidgetInstance>())
        {
            // 组件类型
            if (w.Type is not ("apps" or "todo" or "file"))
                errors.Add($"组件「{w.Id}」的类型无效：{w.Type}（仅支持 apps / todo / file）");

            // 待办面板：条目文本不能为空（已完成标记随意）
            if (w.Type == "todo")
                foreach (var t in w.Todos ?? new List<TodoEntry>())
                    if (string.IsNullOrWhiteSpace(t.Text))
                        errors.Add($"待办面板「{w.Id}」存在空文本的待办条目");

            // 文件窗：条目路径不能为空
            if (w.Type == "file")
                foreach (var f in w.Files ?? new List<FileEntry>())
                    if (string.IsNullOrWhiteSpace(f.Path))
                        errors.Add($"文件窗「{w.Id}」存在空路径的条目");

            if (w.IconSpan < 0 || w.IconSpan > 3)
                errors.Add($"分组「{w.Id}」的 iconSpan 超出范围（0-3）：{w.IconSpan}");
        }

        // 布局（容量、占格）
        errors.AddRange(LayoutValidator.Validate(canvas!.Widgets ?? new List<WidgetInstance>(), cfg.Widget, apps!));

        // 组件引用：widget 引用的 app id 必须存在
        var appIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps!.Apps ?? new List<AppEntry>())
            if (!string.IsNullOrWhiteSpace(a.Id)) appIds.Add(a.Id);
        foreach (var w in canvas.Widgets ?? new List<WidgetInstance>())
            foreach (var id in w.Apps ?? new List<string>())
                if (!appIds.Contains(id))
                    errors.Add($"组件「{w.Id}」引用了不存在的应用「{id}」");

        return errors;
    }
}
