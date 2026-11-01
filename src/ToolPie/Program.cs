using System;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using ToolPie.Config;
using ToolPie.Services;
using WinRT;

namespace ToolPie;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // 隐藏自测入口：不启动 UI，仅验证「拉起应用 + 焦点跟随」是否可用
        if (args.Length > 0 && args[0] == "--selftest-launch")
        {
            SelfTestLaunch(args.Length > 1 ? args[1] : null);
            return;
        }

        ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ => { var app = new App(); });
    }

    private static void SelfTestLaunch(string? appId)
    {
        var cfg = ConfigService.Load();
        var target = appId != null
            ? cfg.Apps.Apps.FirstOrDefault(a => a.Id == appId)
            : cfg.Apps.Apps.FirstOrDefault();

        if (target == null)
        {
            Console.WriteLine("selftest: no app found");
            Environment.Exit(2);
            return;
        }

        Log.Write($"selftest launch: {target.Id} -> {target.Path}");
        var ok = AppLauncher.Launch(target, cfg.Window.Behavior);
        Log.Write("selftest launch result: " + ok);

        Thread.Sleep(Math.Min(cfg.Window.Behavior.FocusWaitMs, 2000));
        Console.WriteLine("selftest done ok=" + ok);
        Environment.Exit(ok ? 0 : 1);
    }
}
