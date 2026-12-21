using System;
using System.Collections.Generic;
using System.Text.Json;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

public class ConfigValidatorTests
{
    private static ToolPieConfig ValidConfig() => new()
    {
        Window = new WindowConfig(),
        Apps = new AppsConfig
        {
            Apps = { new AppEntry { Id = "notepad", Name = "记事本", Path = "notepad.exe" } },
        },
        Canvas = new CanvasFile
        {
            Widgets = { new WidgetInstance { Id = "w1", ColSpan = 3, RowSpan = 2, Apps = { "notepad" } } },
        },
    };

    [Fact]
    public void ValidConfig_NoErrors()
    {
        var errors = ConfigValidator.Validate(ValidConfig());
        Assert.Empty(errors);
    }

    [Fact]
    public void InvalidJson_ReportsSyntaxError()
    {
        var errors = ConfigValidator.ValidateJson("{ this is [ not valid json }");
        Assert.Contains(errors, e => e.Contains("JSON 语法错误"));
    }

    [Fact]
    public void InvalidHotkey_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Window.Hotkey.Primary = "NotAKey";
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("热键格式无效"));
    }

    [Fact]
    public void InvalidBackupHotkey_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Window.Hotkey.Backup = "Ctrl+NoSuchKey";
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("备用热键格式无效"));
    }

    [Fact]
    public void OutOfRangeColumns_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Window.Canvas.Columns = 999;
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("canvas.columns"));
    }

    [Fact]
    public void OutOfRangeCellSize_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Window.Canvas.CellSize = 9999;
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("canvas.cellSize"));
    }

    [Fact]
    public void IconSpanOverridesGlobalSpan()
    {
        var cfg = ValidConfig();
        var widget = cfg.Canvas.Widgets[0];  // 3×2 格
        var style = cfg.Widget;              // 全局 span=1×1 → 容量 6

        Assert.Equal(6, ToolPie.Core.Layout.LayoutValidator.Capacity(widget, style));

        widget.IconSpan = 2;                 // 中图标 2×2 → 容量 1×1 = 1
        Assert.Equal(1, ToolPie.Core.Layout.LayoutValidator.Capacity(widget, style));
        Assert.Equal((2, 2), style.IconSpanFor(widget));
    }

    [Fact]
    public void OutOfRangeIconSpan_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets[0].IconSpan = 9;
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("iconSpan"));
    }

    [Fact]
    public void WidgetOverCapacity_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets[0].Apps.Add("another");
        cfg.Apps.Apps.Add(new AppEntry { Id = "another", Name = "另一个", Path = "calc.exe" });
        // 3×2 格、每格 1×1 → 容量 6，挂 2 个应用仍正常；把 span 缩小到 2×1 容量 2，挂 3 个即超限
        cfg.Canvas.Widgets[0].ColSpan = 2;
        cfg.Canvas.Widgets[0].RowSpan = 1;
        cfg.Canvas.Widgets[0].Apps.Add("third");
        cfg.Apps.Apps.Add(new AppEntry { Id = "third", Name = "第三个", Path = "cmd.exe" });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("放得下"));
    }

    [Fact]
    public void UnknownAppReference_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets[0].Apps.Add("nonexistent-app");
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("不存在的应用"));
    }

    [Fact]
    public void ValidateJson_WithCommentsAndTrailingComma_Accepted()
    {
        const string json = """
            // test comment
            {
              "window": { "hotkey": { "primary": "Win+Alt+Space", }, },
              "apps": { "apps": [ { "id": "notepad", "name": "记事本", "path": "notepad.exe", }, ], },
              "canvas": { "widgets": [ { "id": "w1", "colSpan": 3, "rowSpan": 2, "apps": [ "notepad", ], }, ], },
            }
            """;
        var errors = ConfigValidator.ValidateJson(json);
        Assert.Empty(errors);
    }

    [Fact]
    public void TodoWidget_WithValidEntries_NoErrors()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets.Add(new WidgetInstance
        {
            Id = "todo1",
            Type = "todo",
            ColSpan = 5,
            RowSpan = 6,
            Todos =
            {
                new TodoEntry { Text = "写周报" },
                new TodoEntry { Text = "回复邮件", Done = true },   // 已完成条目同样合法
            },
        });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Empty(errors);
    }

    [Fact]
    public void TodoWidget_EmptyText_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets.Add(new WidgetInstance
        {
            Id = "todo1",
            Type = "todo",
            ColSpan = 5,
            RowSpan = 6,
            Todos = { new TodoEntry { Text = "   " } },
        });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("空文本的待办条目"));
    }

    [Fact]
    public void FileWidget_WithValidEntries_NoErrors()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets.Add(new WidgetInstance
        {
            Id = "file1",
            Type = "file",
            ColSpan = 4,
            RowSpan = 4,
            Files =
            {
                new FileEntry { Name = "项目文档", Path = @"C:\Users\me\Documents\report.docx" },
                new FileEntry { Path = @"D:\Projects\ToolPie" },   // 文件夹
            },
        });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Empty(errors);
    }

    [Fact]
    public void FileWidget_EmptyPath_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets.Add(new WidgetInstance
        {
            Id = "file1",
            Type = "file",
            ColSpan = 4,
            RowSpan = 4,
            Files = { new FileEntry { Name = "空路径", Path = "   " } },
        });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("空路径"));
    }

    [Fact]
    public void UnknownWidgetType_Rejected()
    {
        var cfg = ValidConfig();
        cfg.Canvas.Widgets.Add(new WidgetInstance { Id = "weird", Type = "gadget", ColSpan = 3, RowSpan = 2 });
        var errors = ConfigValidator.Validate(cfg);
        Assert.Contains(errors, e => e.Contains("类型无效"));
    }
}
