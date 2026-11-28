using System;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using ToolPie.Config;
using ToolPie.Native;
using ToolPie.Services;
using WinRT;

namespace ToolPie;

public static class Program
{
    /// <summary>持有单例 Mutex，防止进程存活期间被 GC 回收导致互斥失效。</summary>
    private static Mutex? SingleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        Log.SessionStart("ToolPie process start");
        // 隐藏自测入口：不启动 UI，仅验证「拉起应用 + 焦点跟随」是否可用
        if (args.Length > 0 && args[0] == "--selftest-launch")
        {
            SelfTestLaunch(args.Length > 1 ? args[1] : null);
            return;
        }

        // 单例：已有实例正在运行时，唤醒它唤出面板并退出本进程
        SingleInstanceMutex = new Mutex(true, @"Local\ToolPie.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            ActivateExistingOrSelfExit();
            return;
        }

        ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ => { var app = new App(); });
    }

    /// <summary>找已有实例的消息窗口并投递激活消息；刚启动的实例窗口还没建好时短暂重试。</summary>
    private static void ActivateExistingOrSelfExit()
    {
        for (var i = 0; i < 5; i++)
        {
            if (NativeMessageWindow.ActivateExisting())
            {
                Log.Write("single-instance: activated existing instance");
                return;
            }
            Thread.Sleep(200);
        }

        Log.Write("single-instance: existing instance not found, exiting");
        Environment.Exit(0);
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
