using System;
using System.IO;
using System.Linq;
using ToolPie.Core.Apps;
using Xunit;

namespace ToolPie.Tests;

/// <summary>验证开始菜单扫描：噪音过滤 / 目标去重（用户级优先）/ 解析失败回退 / 排序 / 子目录递归。</summary>
public class InstalledAppsScannerTests : IDisposable
{
    private readonly string _user;
    private readonly string _common;

    public InstalledAppsScannerTests()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "tp-scan-" + Guid.NewGuid().ToString("N")[..8]);
        _user = Path.Combine(baseDir, "user", "Programs");
        _common = Path.Combine(baseDir, "common", "Programs");
        Directory.CreateDirectory(_user);
        Directory.CreateDirectory(_common);
    }

    public void Dispose()
    {
        var baseDir = Directory.GetParent(_user)?.Parent?.FullName;
        if (baseDir != null && Directory.Exists(baseDir))
            Directory.Delete(baseDir, true);
    }

    private static string Lnk(string dir, string name)
    {
        var p = Path.Combine(dir, name);
        File.WriteAllText(p, "");
        return p;
    }

    [Fact]
    public void ScansLnk_ResolvesTarget_AndSortsByName()
    {
        Lnk(_user, "Zebra.lnk");
        Lnk(_user, "Alpha.lnk");

        var list = InstalledAppsScanner.Scan(
            p => "C:/Prog/" + Path.GetFileNameWithoutExtension(p) + ".exe", new[] { _user });

        Assert.Equal(new[] { "Alpha", "Zebra" }, list.Select(i => i.Name).ToArray());
        Assert.Equal("C:/Prog/Alpha.exe", list[0].Path);
        Assert.Equal("C:/Prog/Zebra.exe", list[1].Path);
    }

    [Fact]
    public void SameTarget_Deduplicated_UserRootWins()
    {
        Lnk(_user, "App.lnk");
        Lnk(_common, "App（所有用户）.lnk");

        var list = InstalledAppsScanner.Scan(_ => "C:/Prog/same.exe", new[] { _user, _common });

        var item = Assert.Single(list);
        Assert.Equal("App", item.Name);   // 用户级先扫 → 去重时保有用户级那个
    }

    [Fact]
    public void UnresolvableLnk_FallsBackToLnkPath()
    {
        var lnk = Lnk(_user, "Broken.lnk");

        var list = InstalledAppsScanner.Scan(_ => null, new[] { _user });

        var item = Assert.Single(list);
        Assert.Equal(lnk, item.Path);
    }

    [Fact]
    public void ScansSubfoldersRecursively()
    {
        var web = Path.Combine(_user, "Web");
        Directory.CreateDirectory(web);
        Lnk(web, "Chrome.lnk");

        var list = InstalledAppsScanner.Scan(_ => "C:/chrome.exe", new[] { _user });

        Assert.Single(list);
    }

    [Fact]
    public void EmptyPrograms_ReturnsEmpty()
    {
        Assert.Empty(InstalledAppsScanner.Scan(_ => "C:/x.exe", new[] { _user }));
    }

    [Fact]
    public void MissingRoot_IsSkipped()
    {
        var missing = Path.Combine(_user, "..", "does-not-exist");
        Lnk(_user, "Ok.lnk");

        var list = InstalledAppsScanner.Scan(_ => "C:/ok.exe", new[] { missing, _user });

        Assert.Single(list);
    }

    [Theory]
    [InlineData("卸载 QQ")]
    [InlineData("Uninstall Tool")]
    [InlineData("Supporter Card 卸载工具")]
    [InlineData("帮助文档")]
    [InlineData("Visit Website")]
    [InlineData("Get Started")]   // 快捷方式后缀页常见前缀
    public void NoiseEntries_AreFiltered(string name) => Assert.True(InstalledAppsScanner.IsNoise(name));

    [Theory]
    [InlineData("Google Chrome")]
    [InlineData("Visual Studio 2022")]
    [InlineData("微信")]
    [InlineData("Microsoft Edge")]
    public void RealNames_AreNotFiltered(string name) => Assert.False(InstalledAppsScanner.IsNoise(name));
}