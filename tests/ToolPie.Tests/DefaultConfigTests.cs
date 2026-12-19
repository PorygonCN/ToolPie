using System.Linq;
using System.Reflection;
using System.Text.Json;
using ToolPie.Config;
using Xunit;

namespace ToolPie.Tests;

/// <summary>内嵌默认配置（src/ToolPie.Core/Config/toolpie.default.jsonc，嵌入式资源）的加载与内容测试。
/// 保证 fork 后改 JSONC 能被 <see cref="ConfigService.DefaultRoot"/> 拾取，且不破坏结构 / 校验。</summary>
public class DefaultConfigTests
{
    [Fact]
    public void DefaultJson_IsEmbedded()
    {
        // 资源必须在程序集里，且与 ConfigService.DefaultJsonResource 的约定名一致；
        // 否则 DefaultRoot 会静默退回 C# 兜底（兜底数据与 JSONC 相同，内容测试察觉不到），这条专门防失联。
        var names = typeof(ConfigService).Assembly.GetManifestResourceNames();
        Assert.Contains(names, n => n == "ToolPie.Core.Config.toolpie.default.jsonc");
    }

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