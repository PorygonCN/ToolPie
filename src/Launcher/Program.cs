using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

// ToolPie 单文件启动器：从自身内嵌的 payload（压缩的框架依赖 ToolPie 目录）释放完整程序，
// 再拉起真正的 ToolPie.exe。对外只有一个 exe；常规版解压缓存在 %LOCALAPPDATA%\ToolPie\app\，
// 便携版（构建期硬编码 PORTABLE）全部解压到外层 exe 所在文件夹（数据与程序同根，
// 「所有产生的文件都放到当前所在文件夹」）。按 payload 哈希作废 —— 同一份产物只解压一次。
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var payload = ReadPayload();
            var hash = Convert.ToHexString(SHA256.HashData(payload))[..12];
#if PORTABLE
            var baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
#else
            var baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ToolPie");
#endif
            var appDir = Path.Combine(baseDir, "app", hash);

            var marker = Path.Combine(appDir, ".ready");
            if (!File.Exists(marker))
            {
                var tmp = appDir + ".tmp";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(tmp);
                using (var ms = new MemoryStream(payload))
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
                    zip.ExtractToDirectory(tmp, true);
                File.WriteAllText(Path.Combine(tmp, ".ready"), DateTime.UtcNow.ToString("O"));

                if (Directory.Exists(appDir)) Directory.Delete(appDir, true);
                Directory.Move(tmp, appDir);
            }

            // 开机自启目标：把外层启动器自身路径留给内层程序（Run 键必须指外层 exe，
            // 内层 exe 在 %LOCALAPPDATA%\ToolPie\app\{hash} 的目录随 payload 哈希变化，更新后会失效）。
            // 每次启动都刷新，启动器被移动/复制后自启目标也随之更新。
            try { File.WriteAllText(Path.Combine(appDir, "launcher.path"), Environment.ProcessPath ?? "ToolPie.exe"); }
            catch { /* 标记写不进不阻塞启动 */ }

            var exe = Path.Combine(appDir, "ToolPie.exe");
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                WorkingDirectory = appDir,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var proc = Process.Start(psi) ?? throw new InvalidOperationException("start failed");
            proc.WaitForExit();
            return proc.ExitCode;
        }
        catch (Exception ex)
        {
#if PORTABLE
            var msg = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
#else
            var msg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolPie");
#endif
            Directory.CreateDirectory(msg);
            File.AppendAllText(Path.Combine(msg, "launcher-error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n");
            return 1;
        }
    }

    /// <summary>内嵌资源名 "payload"：由 build-single.ps1 把框架依赖 ToolPie 的 publish 目录压缩后附到 exe 里。</summary>
    private static byte[] ReadPayload()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("payload")
            ?? throw new FileNotFoundException("embedded payload not found");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}