using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using ToolPie.Core.Update;

namespace ToolPie.Services;

/// <summary>
/// 更新检查与自动更新的应用层封装：查 GitHub 最新版 → 下载发布资产 → 重启换新。
/// 检查逻辑（版本比较/JSON 解析）在 ToolPie.Core.Update.UpdateCheck，这里只做网络与进程编排。
/// </summary>
public static class UpdateService
{
    private static readonly HttpClient Http;

    static UpdateService()
    {
        Http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"ToolPie/{AppInfo.Version}");
    }

    /// <summary>查 GitHub releases/latest；无发布/解析失败返回 null。网络异常直接抛出，由调用方兜底。</summary>
    public static async Task<UpdateInfo?> FetchLatestAsync(string owner = UpdateCheck.Owner, string repo = UpdateCheck.Repo)
    {
        using var resp = await Http.GetAsync(UpdateCheck.ApiUrl(owner, repo), HttpCompletionOption.ResponseHeadersRead)
            .ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        return UpdateCheck.ParseLatest(json, owner, repo);
    }

    /// <summary>下载发布资产到 destDir\ToolPie.exe.new（校验 PE 头）；成功返回路径，失败返回 null。</summary>
    public static async Task<string?> DownloadAssetAsync(UpdateInfo info, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var dest = Path.Combine(destDir, "ToolPie.exe.new");

        try
        {
            using var resp = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            await using var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            await using var file = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
            await src.CopyToAsync(file).ConfigureAwait(false);

            if (!LooksLikeExe(dest)) return null;
            return dest;
        }
        catch
        {
            TryDelete(dest);
            return null;
        }
    }

    /// <summary>
    /// 拉起后台更新脚本：等旧进程（内层 + 外层启动器，同名 ToolPie）退出后，
    /// 用已下载的新 exe 覆盖 target、启动新版，然后清理临时文件。随即返回，由调用方结束本进程。
    /// </summary>
    public static void LaunchUpdater(string newExe, string targetExe)
    {
        var script = Path.Combine(Path.GetDirectoryName(newExe)!, "apply-update.ps1");
        var log = Path.Combine(Path.GetDirectoryName(targetExe)!, "update-error.log");

        var ps =
            "$ErrorActionPreference = 'Stop'\r\n" +
            $"$target = '{targetExe}'\r\n" +
            $"$new = '{newExe}'\r\n" +
            $"$script = '{script}'\r\n" +
            $"$log = '{log}'\r\n" +
            "try {\r\n" +
            "  $deadline = (Get-Date).AddSeconds(60)\r\n" +
            "  while ((Get-Process ToolPie -ErrorAction SilentlyContinue) -and ((Get-Date) -lt $deadline)) { Start-Sleep -Milliseconds 300 }\r\n" +
            "  Copy-Item -Force $new $target\r\n" +
            "  Remove-Item -Force $new, $script -ErrorAction SilentlyContinue\r\n" +
            "  Start-Process -FilePath $target\r\n" +
            "} catch {\r\n" +
            "  (\"[\" + (Get-Date) + \"] \" + $_.Exception.Message) | Out-File -Append -FilePath $log -Encoding utf8\r\n" +
            "  # 更新失败就把旧版拉起来，不静默丢进程\r\n" +
            "  Start-Process -FilePath $target -ErrorAction SilentlyContinue\r\n" +
            "}\r\n";
        File.WriteAllText(script, ps);

        Process_StartHidden("powershell.exe",
            "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"" + script + "\"");
    }

    private static bool LooksLikeExe(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            if (fs.Length < 2) return false;
            return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* 忽略 */ }
    }

    private static void Process_StartHidden(string fileName, string arguments)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        System.Diagnostics.Process.Start(psi);
    }
}