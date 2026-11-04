using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ToolPie.Services;

namespace ToolPie.Services;

/// <summary>设置窗口的界面状态（分栏比例等），与业务配置分离，独立落在 appdata，拖拽即写。</summary>
public static class UiStateStore
{
    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ToolPie");

    public static string FilePath => Path.Combine(Dir, "ui-state.json");

    /// <summary>内容区占（内容区+预览区）的比例，0.25~0.75。</summary>
    public static double SplitRatio { get; set; } = 0.46;

    /// <summary>overlay 非全屏模式下的窗口矩形 [left, top, width, height]（物理像素），全屏模式不记录。</summary>
    public static int[]? OverlayRect { get; set; }

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            if (doc.RootElement.TryGetProperty("splitRatio", out var r) && r.TryGetDouble(out var v))
                SplitRatio = Math.Clamp(v, 0.25, 0.75);
            if (doc.RootElement.TryGetProperty("overlayRect", out var o) && o.ValueKind == JsonValueKind.Array
                && o.GetArrayLength() == 4)
            {
                var arr = o.EnumerateArray().Select(x => x.GetInt32()).ToArray();
                if (arr.All(x => x > -20000 && x < 20000))
                    OverlayRect = arr;
            }
        }
        catch
        {
            // 状态文件损坏时忽略，用默认值
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new
            {
                splitRatio = Math.Round(SplitRatio, 3),
                overlayRect = OverlayRect,
            }));
        }
        catch
        {
            // 写失败不值得打断设置流程
        }
    }
}