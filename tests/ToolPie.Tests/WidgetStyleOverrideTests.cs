using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

/// <summary>
/// 组件外观「全局默认 + 实例覆盖」：WidgetStyleOverride 逐项覆盖、ForWidget 合并解析、
/// 覆盖计数不掺自身计算属性、序列化只落非 null 覆盖项（null = 跟随全局默认）。
/// </summary>
public class WidgetStyleOverrideTests
{
    private static WidgetStyleConfig DefaultStyle() => new WidgetStyleConfig
    {
        Frame = new WidgetFrameStyle { ShowBorder = true, BorderColor = "#123456", BorderOpacity = 0.4, CornerRadius = 12 },
        Layout = new WidgetLayoutStyle { BoxMargin = 8, BoxPadding = 9, CellSpacing = 10 },
        Cell = new WidgetCellStyle { ShowLabel = false, LabelHeightRatio = 0.24, BorderColor = "#FEFEFE" },
        Header = new WidgetHeaderStyle { Show = true, Height = 34, FontSize = 15 },
        Hover = new WidgetHoverStyle { Animation = true, BorderColor = "#ABC123" },
    };

    private static WidgetInstance Instance(WidgetStyleOverride? style) => new()
    {
        Id = "grp1",
        Type = "apps",
        Col = 0,
        Row = 0,
        Style = style,
    };

    [Fact]
    public void ForWidget_NoOverride_ReturnsGlobalInstance()
    {
        var global = DefaultStyle();
        var merged = global.ForWidget(Instance(null));
        Assert.Same(global, merged);
    }

    [Fact]
    public void ForWidget_MergesOverrideOverGlobal()
    {
        var global = DefaultStyle();
        var w = Instance(new WidgetStyleOverride
        {
            FrameShowBorder = false,
            FrameCornerRadius = 6,
            LayoutBoxPadding = 22,
            CellShowLabel = true,
            HeaderShow = false,
        });

        var merged = global.ForWidget(w);

        // 覆盖项取实例值
        Assert.False(merged.Frame.ShowBorder);
        Assert.Equal(6, merged.Frame.CornerRadius);
        Assert.Equal(22, merged.Layout.BoxPadding);
        Assert.True(merged.Cell.ShowLabel);
        Assert.False(merged.Header.Show);

        // 未覆盖项回退全局默认
        Assert.Equal(0.4, merged.Frame.BorderOpacity);
        Assert.Equal(8, merged.Layout.BoxMargin);
        Assert.Equal(0.24, merged.Cell.LabelHeightRatio);
        Assert.Equal(34, merged.Header.Height);
        Assert.Equal("#ABC123", merged.Hover.BorderColor);

        // 不污染全局默认
        Assert.True(global.Frame.ShowBorder);
        Assert.Equal(12, global.Frame.CornerRadius);
        Assert.False(global.Cell.ShowLabel);
    }

    [Fact]
    public void GlobalDefaultChange_FollowsUnoverriddenFields()
    {
        var global = DefaultStyle();
        var w = Instance(new WidgetStyleOverride { FrameShowBorder = false });

        // 全局默认改了透明度和圆角（覆盖上没动这俩）→ 合并结果跟着新默认
        global.Frame.BorderOpacity = 0.8;
        global.Frame.CornerRadius = 20;
        var merged = global.ForWidget(w);

        Assert.False(merged.Frame.ShowBorder);           // 被覆盖项保持实例值
        Assert.Equal(0.8, merged.Frame.BorderOpacity);   // 未覆盖项跟随全局改动
        Assert.Equal(20, merged.Frame.CornerRadius);
    }

    [Fact]
    public void OverriddenCount_OnlyCountsExplicitValues()
    {
        var empty = new WidgetStyleOverride();
        Assert.Equal(0, empty.OverriddenCount);

        var one = new WidgetStyleOverride { FrameShowBorder = false };   // 显式 false 也是覆盖
        Assert.Equal(1, one.OverriddenCount);

        var two = new WidgetStyleOverride { FrameShowBorder = false, LayoutBoxPadding = 12 };
        Assert.Equal(2, two.OverriddenCount);
    }

    [Fact]
    public void Style_NullFieldsOmitted_OnSerialize()
    {
        var w = Instance(new WidgetStyleOverride { FrameShowBorder = false, LayoutBoxMargin = 16 });

        var json = JsonSerializer.Serialize(w, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,  // 与 ConfigService.Write 相同：null 会写，但覆盖注解须豁免
        });
        using var doc = JsonDocument.Parse(json);
        var style = doc.RootElement.GetProperty("Style");  // 配置键与别的属性一致用 PascalCase

        // 只落显式覆盖的项
        Assert.False(style.GetProperty("FrameShowBorder").GetBoolean());
        Assert.Equal(16, style.GetProperty("LayoutBoxMargin").GetDouble());
        Assert.False(style.TryGetProperty("FrameBorderColor", out _));
        Assert.False(style.TryGetProperty("CellShowLabel", out _));
        Assert.False(style.TryGetProperty("OverriddenCount", out _));
    }

    [Fact]
    public void Widget_WithoutOverride_OmitsStyleKey()
    {
        var w = Instance(null);
        var json = JsonSerializer.Serialize(w, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        });
        using var doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.TryGetProperty("Style", out _));
    }

    [Fact]
    public void Style_RoundTrips_ThroughJson()
    {
        var json = """
        {
          "id": "grp1",
          "type": "apps",
          "col": 0,
          "row": 0,
          "style": {
            "frameShowBorder": false,
            "cellBackground": "#112233"
          }
        }
        """;

        var w = JsonSerializer.Deserialize<WidgetInstance>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        })!;

        Assert.NotNull(w.Style);
        Assert.Equal(2, w.Style.OverriddenCount);
        Assert.False(w.Style.FrameShowBorder);
        Assert.Equal("#112233", w.Style.CellBackground);
        Assert.Null(w.Style.FrameCornerRadius);

        // 合并后生效样式如预期，null 覆盖项回退默认
        var merged = DefaultStyle().ForWidget(w);
        Assert.False(merged.Frame.ShowBorder);
        Assert.Equal("#112233", merged.Cell.Background);
        Assert.Equal("#123456", merged.Frame.BorderColor);
    }
}