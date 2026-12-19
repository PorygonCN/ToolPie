using System.Linq;
using System.Text.Json;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

/// <summary>内嵌默认配置（src/ToolPie.Core/Config/toolpie.default.json，嵌入式资源）的加载与内容测试。
/// 保证 fork 后改 JSON 能被 <see cref="ConfigService.DefaultRoot"/> 拾取，且不破坏结构 / 校验。</summary>
public class DefaultConfigTests
{
    [Fact]
    public void DefaultRoot_EmbedsDemoAppsAndCanvas()
    {
        var root = ConfigService.DefaultRoot();

        // demo 应用库：8 个 Windows 全系系统程序
        Assert.Equal(8, root.Apps.Apps.Count);
        Assert.Equal("notepad", root.Apps.Apps[0].Id);
        Assert.Contains(root.Apps.Apps, a => a.Id == "charmap");

        // demo 画布：两组应用分组 + 待办面板
        Assert.Equal(3, root.Canvas.Widgets.Count);
        var todo = root.Canvas.Widgets.Single(w => w.Type == "todo");
        Assert.Equal(3, todo.Todos.Count);
        Assert.Contains(todo.Todos, t => t.Done);
    }

    [Fact]
    public void DefaultRoot_PassesValidation()
    {
        // 序列化后的默认配置必须通过完整校验（写盘前 ConfigValidator 同款校验）
        var root = ConfigService.DefaultRoot();
        var json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
        Assert.Empty(ConfigValidator.ValidateJson(json));
    }

    [Fact]
    public void DefaultRoot_ReturnsFreshInstances()
    {
        // 每次返回独立新实例：调用方（首次运行 / 迁移 / 恢复默认后持有 Root）的修改不得污染下次默认
        var a = ConfigService.DefaultRoot();
        a.Apps.Apps.Clear();
        a.Canvas.Widgets.Clear();

        var b = ConfigService.DefaultRoot();
        Assert.Equal(8, b.Apps.Apps.Count);
        Assert.Equal(3, b.Canvas.Widgets.Count);
    }
}