using System;
using System.Text.Json;

namespace ToolPie.Core.Update;

/// <summary>一次「存在新版本」的结果：最新 tag + 版本号 + 发布页/下载地址。</summary>
public sealed record UpdateInfo(string Tag, Version Version, string ReleaseUrl, string AssetUrl);

/// <summary>
/// 更新检查的纯逻辑部分（无 UI / 日志依赖，放 Core 便于单测）：
/// 解析 GitHub releases/latest 响应、版本号比较、地址组装。网络请求与下载由应用层负责。
/// 仓库固定为 PorygonCN/ToolPie（开源主页见 README），不做配置化。
/// </summary>
public static class UpdateCheck
{
    public const string Owner = "PorygonCN";
    public const string Repo = "ToolPie";
    public const string AssetName = "ToolPie.exe";

    public static string ApiUrl(string owner = Owner, string repo = Repo)
        => $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

    public static string ReleaseUrl(string tag, string owner = Owner, string repo = Repo)
        => $"https://github.com/{owner}/{repo}/releases/tag/{tag}";

    /// <summary>始终指向最新版发布资产的下载地址（GitHub 自动 302 到具体 tag）。</summary>
    public static string AssetUrl(string owner = Owner, string repo = Repo)
        => $"https://github.com/{owner}/{repo}/releases/latest/download/{AssetName}";

    /// <summary>解析 "v0.14.0"（可带 v 前缀，忽略 -alpha/+meta 后缀）为 Version；失败返回 false。</summary>
    public static bool TryParseTag(string tag, out Version version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(tag)) return false;

        var text = tag.Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text[1..];
        var cut = text.IndexOfAny(new[] { '-', '+' });
        if (cut >= 0) text = text[..cut];

        return Version.TryParse(text, out version!);
    }

    /// <summary>latest 是否比 current 新（版本号数值比较，相等不算新）。</summary>
    public static bool IsNewer(UpdateInfo info, Version current) => info.Version > current;

    /// <summary>解析 GitHub releases/latest 的 JSON 内容为 UpdateInfo；
    /// 缺 tag / 版本号不合法 / JSON 结构异常时返回 null（不抛异常，调用方可直接判空）。</summary>
    public static UpdateInfo? ParseLatest(string json, string owner = Owner, string repo = Repo)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(tag) || !TryParseTag(tag, out var version)) return null;

            var html = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(html)) html = ReleaseUrl(tag, owner, repo);

            // 优先取与发布资产名一致的浏览器下载地址；取不到再退回 latest/download 恒定地址
            var asset = "";
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(url)) asset = url;
                }
            }
            if (string.IsNullOrEmpty(asset)) asset = AssetUrl(owner, repo);

            return new UpdateInfo(tag, version, html, asset);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}