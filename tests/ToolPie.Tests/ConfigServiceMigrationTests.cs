using System.Text.Json.Nodes;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

/// <summary>旧版 window.widget 平铺结构 → 新版顶层 widget 分组结构的自动迁移测试。</summary>
public class ConfigServiceMigrationTests
{
    // 旧结构：程序框样式全部埋在 window.widget 下的平铺字段
    private const string LegacyJson = """
    {
      // 旧版三合一：窗口/样式/行为 + 应用库 + 画布布局
      "window": {
        "hotkey": { "primary": "Ctrl+Shift+Space" },
        "widget": {
          "showBorder": true,
          "borderColor": "#112233",
          "borderThickness": 2,
          "glow": false,
          "cornerRadius": 10,
          "boxMargin": 5,
          "boxPadding": 4,
          "cellSpacing": 3,
          "cellShowLabel": false,
          "cellSpanX": 2,
          "cellSpanY": 1,
          "showHeader": false,
          "headerHeight": 30,
          "headerFontSize": 14,
          "hoverScale": 1.1
        }
      },
      "apps": { }
    }
    """;

    [Fact]
    public void LegacyFlatWidget_MigratesToTopLevelGroups()
    {
        var node = JsonNode.Parse(ConfigService.NormalizeStructure(LegacyJson))!.AsObject();

        // window.widget 已移除
        var window = node["window"]!.AsObject();
        Assert.Null(window["widget"]);

        // 顶层 widget 含五个分组（迁移输出使用与模型属性一致的规范键名）
        var widget = node["Widget"]!.AsObject();
        Assert.NotNull(widget["Frame"]);
        Assert.NotNull(widget["Layout"]);
        Assert.NotNull(widget["Cell"]);
        Assert.NotNull(widget["Header"]);
        Assert.NotNull(widget["Hover"]);

        // 字段已落入正确分组（迁移键名按新结构大写输出）
        var frame = widget["Frame"]!.AsObject();
        Assert.True((bool)frame["ShowBorder"]!);
        Assert.Equal("#112233", (string)frame["BorderColor"]!);
        Assert.Equal(2, (int)frame["BorderThickness"]!);
        Assert.False((bool)frame["Glow"]!);
        Assert.Equal(10, (int)frame["CornerRadius"]!);

        var layout = widget["Layout"]!.AsObject();
        Assert.Equal(5, (int)layout["BoxMargin"]!);
        Assert.Equal(4, (int)layout["BoxPadding"]!);
        Assert.Equal(3, (int)layout["CellSpacing"]!);

        var cell = widget["Cell"]!.AsObject();
        Assert.False((bool)cell["ShowLabel"]!);
        Assert.Equal(2, (int)cell["SpanX"]!);
        Assert.Equal(1, (int)cell["SpanY"]!);

        var header = widget["Header"]!.AsObject();
        Assert.False((bool)header["Show"]!);
        Assert.Equal(30, (int)header["Height"]!);
        Assert.Equal(14, (int)header["FontSize"]!);

        var hover = widget["Hover"]!.AsObject();
        Assert.Equal(1.1, (double)hover["Scale"]!);
    }

    [Fact]
    public void NewStructure_Unchanged()
    {
        const string json = """
        { "window": { }, "widget": { "frame": { }, "layout": { } } }
        """;
        Assert.Equal(json, ConfigService.NormalizeStructure(json));
    }

    [Fact]
    public void MissingWidget_Unchanged()
    {
        const string json = """{ "window": { "hotkey": { } } }""";
        Assert.Equal(json, ConfigService.NormalizeStructure(json));
    }

    [Fact]
    public void RoundTrip_DeserializesGroups()
    {
        var cfg = ConfigService.Deserialize(ConfigService.NormalizeStructure(LegacyJson));
        Assert.NotNull(cfg);
        Assert.False(cfg.Widget.Cell.ShowLabel);
        Assert.Equal(2.0, cfg.Widget.Cell.SpanX);
        Assert.Equal(1.0, cfg.Widget.Cell.SpanY);
        Assert.Equal(10, cfg.Widget.Frame.CornerRadius);
        Assert.Equal(5.0, cfg.Widget.Layout.BoxMargin);
        Assert.False(cfg.Widget.Header.Show);
        Assert.Equal(30.0, cfg.Widget.Header.Height);
        Assert.Equal(1.1, cfg.Widget.Hover.Scale);
    }
}