using System;
using ToolPie.Core.Update;
using Xunit;

namespace ToolPie.Tests;

public class UpdateCheckTests
{
    [Theory]
    [InlineData("v0.14.0", 0, 14, 0)]
    [InlineData("0.14.0", 0, 14, 0)]
    [InlineData("v1.2.3", 1, 2, 3)]
    [InlineData("v1.2.3-beta", 1, 2, 3)]   // 忽略 -pre 后缀
    [InlineData("v1.2.3+abc", 1, 2, 3)]    // 忽略 +meta 后缀
    [InlineData("V0.1.1", 0, 1, 1)]        // 大小写不敏感前缀
    public void TryParseTag_ParsesCommonTags(string tag, int major, int minor, int build)
    {
        Assert.True(UpdateCheck.TryParseTag(tag, out var v));
        Assert.Equal(new Version(major, minor, build), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("v")]
    [InlineData(null)]
    public void TryParseTag_RejectsInvalid(string? tag)
    {
        Assert.False(UpdateCheck.TryParseTag(tag!, out _));
    }

    [Fact]
    public void IsNewer_ComparesNumerically()
    {
        var current = new Version(0, 14, 0);
        var newer = new UpdateInfo("v1.0.0", new Version(1, 0, 0), "url", "url");
        var older = new UpdateInfo("v0.13.0", new Version(0, 13, 0), "url", "url");
        var same = new UpdateInfo("v0.14.0", new Version(0, 14, 0), "url", "url");

        Assert.True(UpdateCheck.IsNewer(newer, current));
        Assert.False(UpdateCheck.IsNewer(older, current));
        Assert.False(UpdateCheck.IsNewer(same, current)); // 相等不算新
    }

    [Fact]
    public void ParseLatest_ReadsAssetsAndPrefersMatchingAssetUrl()
    {
        const string json = """
        {
          "tag_name": "v0.14.0",
          "html_url": "https://github.com/PorygonCN/ToolPie/releases/tag/v0.14.0",
          "assets": [
            { "name": "ToolPie.exe", "browser_download_url": "https://github.com/PorygonCN/ToolPie/releases/download/v0.14.0/ToolPie.exe", "size": 11000000 },
            { "name": "Source.zip", "browser_download_url": "https://github.com/PorygonCN/ToolPie/archive/refs/tags/v0.14.0.zip" }
          ]
        }
        """;

        var info = UpdateCheck.ParseLatest(json);

        Assert.NotNull(info);
        Assert.Equal("v0.14.0", info!.Tag);
        Assert.Equal(new Version(0, 14, 0), info.Version);
        Assert.Equal("https://github.com/PorygonCN/ToolPie/releases/tag/v0.14.0", info.ReleaseUrl);
        Assert.Equal("https://github.com/PorygonCN/ToolPie/releases/download/v0.14.0/ToolPie.exe", info.AssetUrl);
    }

    [Fact]
    public void ParseLatest_FallsBackToLatestDownloadUrl_WhenAssetMissing()
    {
        const string json = """{ "tag_name": "v0.14.0", "assets": [ { "name": "Other.zip" } ] }""";

        var info = UpdateCheck.ParseLatest(json);

        Assert.NotNull(info);
        Assert.Equal(UpdateCheck.AssetUrl(), info!.AssetUrl);
    }

    [Fact]
    public void ParseLatest_ReturnsNull_ForInvalidPayloads()
    {
        Assert.Null(UpdateCheck.ParseLatest("{ not json }"));
        Assert.Null(UpdateCheck.ParseLatest("{}"));            // 无 tag
        Assert.Null(UpdateCheck.ParseLatest("""{ "tag_name": "nope" }""")); // tag 解析失败
    }
}