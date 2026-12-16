using System.Text.Json;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

/// <summary>背景设置：背景图字段默认值 + 与配置使用的 JSON 序列化选项一致（属性名规则如
/// 既有配置：PascalCase 保留、忽略 null、读写属性按原样）。</summary>
public class OverlayConfigTests
{
    private static readonly JsonSerializerOptions RoundTrip = new() { WriteIndented = true };

    [Fact]
    public void BackgroundImage_Defaults_Empty()
    {
        var o = new OverlayConfig();
        Assert.Equal("", o.BackgroundImage);
        Assert.Equal(0.35, o.BackgroundImageOpacity);
        // 原有的背景色/透明度默认不受重构影响
        Assert.Equal("#0C1320", o.Background);
        Assert.Equal(0.20, o.BackgroundOpacity);
    }

    [Fact]
    public void BackgroundImage_RoundTrips()
    {
        var o = new OverlayConfig
        {
            Background = "#223344",
            BackgroundOpacity = 0.5,
            BackgroundImage = @"C:\Pictures\wall.jpg",
            BackgroundImageOpacity = 0.8,
        };

        var json = JsonSerializer.Serialize(o, RoundTrip);
        var back = JsonSerializer.Deserialize<OverlayConfig>(json, RoundTrip);

        Assert.NotNull(back);
        Assert.Equal("#223344", back.Background);
        Assert.Equal(0.5, back.BackgroundOpacity);
        Assert.Equal(@"C:\Pictures\wall.jpg", back.BackgroundImage);
        Assert.Equal(0.8, back.BackgroundImageOpacity);
    }
}