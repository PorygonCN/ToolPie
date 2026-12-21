using System;
using System.IO;
using System.Linq;
using ToolPie.Core.Apps;
using Xunit;

namespace ToolPie.Tests;

/// <summary>桌面图标扫描：根目录注入（临时目录）/ 快捷方式扩展名识别 / 噪音过滤 / 同名去重（用户优先）/ 排序 / 缺失根跳过。</summary>
public class DesktopScannerTests : IDisposable
{
    private readonly string _user;
    private readonly string _common;
    private readonly string _base;

    public DesktopScannerTests()
    {
        _base = Path.Combine(Path.GetTempPath(), "tp-desktop-" + Guid.NewGuid().ToString("N")[..8]);
        _user = Path.Combine(_base, "user");
        _common = Path.Combine(_base, "common");
        Directory.CreateDirectory(_user);
        Directory.CreateDirectory(_common);
    }

    public void Dispose()
    {
        if (Directory.Exists(_base)) Directory.Delete(_base, true);
    }

    private static string Lnk(string dir, string name)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, "");
        return p;
    }

    [Fact]
    public void ScansLnkAndUrl_SortedByName()
    {
        Lnk(_user, "Zebra.lnk");
        Lnk(_user, "Alpha.lnk");
        Lnk(_user, "Web Portal.url");

        var items = DesktopScanner.Scan(new[] { _user });

        Assert.Equal(new[] { "Alpha", "Web Portal", "Zebra" }, items.Select(i => i.Name).ToArray());
        Assert.True(items.All(i => i.Path.EndsWith(".lnk") || i.Path.EndsWith(".url")));
    }

    [Fact]
    public void NonShortcutFiles_AreIgnored()
    {
        Lnk(_user, "App.lnk");
        File.WriteAllText(Path.Combine(_user, "notes.txt"), "x");

        var items = DesktopScanner.Scan(new[] { _user });

        Assert.Single(items);
    }

    [Fact]
    public void SameNameDeduplicated_UserRootWins()
    {
        Lnk(_user, "Chrome.lnk");
        Lnk(_common, "Chrome.lnk");

        var items = DesktopScanner.Scan(new[] { _user, _common });

        var item = Assert.Single(items);
        Assert.Equal(_user, Path.GetDirectoryName(item.Path));   // 用户级先扫 — 保留用户桌面那份
    }

    [Fact]
    public void MissingRoot_IsSkipped()
    {
        var missing = Path.Combine(_base, "does-not-exist");
        Lnk(_user, "Ok.lnk");

        var items = DesktopScanner.Scan(new[] { missing, _user });

        Assert.Single(items);
    }

    [Fact]
    public void EmptyDesktops_ReturnEmpty()
    {
        Assert.Empty(DesktopScanner.Scan(new[] { _user, _common }));
    }

    [Theory]
    [InlineData("卸载 QQ.lnk")]
    [InlineData("Uninstall Tool.lnk")]
    public void NoiseEntries_AreFiltered(string name)
    {
        Lnk(_user, name);
        Assert.Empty(DesktopScanner.Scan(new[] { _user }));
    }

    [Theory]
    [InlineData("Google Chrome.lnk")]
    [InlineData("Visual Studio 2022.lnk")]
    [InlineData("我的文档.url")]
    public void RealIcons_AreNotFiltered(string name)
    {
        Lnk(_user, name);
        Assert.NotEmpty(DesktopScanner.Scan(new[] { _user }));
    }
}