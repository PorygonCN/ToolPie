using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ToolPie.Config;
using ToolPie.Core.Apps;
using ToolPie.Core.Layout;
using Xunit;

namespace ToolPie.Tests;

/// <summary>桌面图标 → 应用库 + 画布分组的构建：数量攻略 / 分组容量 / 引用完整性 / 不重叠 / 校验通过。</summary>
public class DesktopDefaultLayoutTests
{
    private static List<AppEntry> Icons(int count)
        => Enumerable.Range(0, count)
            .Select(i => new AppEntry { Name = $"App {i:D2}", Path = $"C:/desktop/app{i:D2}.lnk" })
            .ToList();

    private static (AppsConfig apps, CanvasFile canvas) Build(int count) => DesktopDefaultLayout.Build(Icons(count));

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(60)]
    public void AllIcons_LandedInLibrary(int count)
    {
        var (apps, _) = Build(count);
        Assert.Equal(count, apps.Apps.Count);
        Assert.Equal(apps.Apps.Count, apps.Apps.Select(a => a.Id).Distinct().Count());   // id 唯一
    }

    [Fact]
    public void UpTo16_GetsTodoGuidePanel()
    {
        // ≤16 个图标 = ≤2 组，右侧空位放待办引导面板
        var (_, canvas) = Build(16);
        Assert.Contains(canvas.Widgets, w => w.Type == "todo");
    }

    [Fact]
    public void MoreThan16_NoTodo_AllDesktopGroups()
    {
        // >16 个图标 = ≥3 组，第一行已铺满 → 不再放引导面板，画布全是桌面分组
        var (_, canvas) = Build(17);
        Assert.DoesNotContain(canvas.Widgets, w => w.Type == "todo");
        Assert.All(canvas.Widgets, w => Assert.Equal("apps", w.Type));
        Assert.Equal(3, canvas.Widgets.Count);   // 17 个 → 3 组（8/8/1）
    }

    [Fact]
    public void EachGroup_RespectsCapacity()
    {
        var (apps, canvas) = Build(60);
        var style = new WidgetStyleConfig();
        foreach (var w in canvas.Widgets.Where(w => w.Type == "apps"))
        {
            Assert.True(w.Apps.Count <= LayoutValidator.Capacity(w, style),
                $"group {w.Id} holds {w.Apps.Count} but capacity is {LayoutValidator.Capacity(w, style)}");
        }
    }

    [Fact]
    public void Groups_DoNotOverlap()
    {
        var (_, canvas) = Build(25);
        var appGroups = canvas.Widgets.Where(w => w.Type == "apps").ToList();
        for (var i = 0; i < appGroups.Count; i++)
            for (var j = i + 1; j < appGroups.Count; j++)
                Assert.False(LayoutValidator.Overlaps(
                        appGroups[j].Col, appGroups[j].Row, appGroups[j].ColSpan, appGroups[j].RowSpan, appGroups[i]),
                    $"groups {appGroups[i].Id} and {appGroups[j].Id} overlap");
    }

    [Fact]
    public void WidgetRefs_AllExistInLibrary()
    {
        var (apps, canvas) = Build(42);
        var ids = apps.Apps.Select(a => a.Id).ToHashSet();
        foreach (var w in canvas.Widgets)
            Assert.All(w.Apps, id => Assert.Contains(id, ids));
    }

    [Fact]
    public void BuiltRoot_PassesFullValidation()
    {
        var root = ConfigService.DefaultRoot();
        (root.Apps, root.Canvas) = DesktopDefaultLayout.Build(Icons(30));
        var json = JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true });
        Assert.Empty(ConfigValidator.ValidateJson(json));
    }

    [Fact]
    public void PureChineseNames_FallBackToAppPrefixedId()
    {
        var icons = new List<AppEntry> { new() { Name = "记事本", Path = "C:/x.lnk" } };
        var (apps, _) = DesktopDefaultLayout.Build(icons);
        Assert.Equal("app", apps.Apps[0].Id);
    }

    [Fact]
    public void DuplicateSlugNames_GetUniquefied()
    {
        var icons = new List<AppEntry>
        {
            new() { Name = "Visual Studio", Path = "C:/v1.lnk" },
            new() { Name = "Visual Studio", Path = "C:/v2.lnk" },
        };
        var (apps, _) = DesktopDefaultLayout.Build(icons);
        Assert.Equal(2, apps.Apps.Select(a => a.Id).Distinct().Count());
    }
}