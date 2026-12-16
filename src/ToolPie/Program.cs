using System;
using System.Threading;
using Microsoft.UI.Xaml;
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
        // WinAppSDK 单文件发布要求：程序入口前把自解压基准目录指到当前 exe 目录
        //（Microsoft.WindowsAppSDK.SingleFile.targets 的静态告警，代码里实际满足）。
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        Log.SessionStart("ToolPie process start");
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
                Log.Info("single-instance: activated existing instance");
                return;
            }
            Thread.Sleep(200);
        }

        Log.Info("single-instance: existing instance not found, exiting");
        Environment.Exit(0);
    }

    }
