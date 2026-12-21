using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ToolPie.Config;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>拉起应用，并在配置要求时把焦点交给新启动的窗口。</summary>
public static class AppLauncher
{
    public static bool Launch(AppEntry app, BehaviorConfig behavior, Action? afterLaunch = null)
    {
        if (string.IsNullOrWhiteSpace(app.Path)) return false;

        try
        {
            var psi = new ProcessStartInfo(app.Path) { UseShellExecute = true };
            if (!string.IsNullOrWhiteSpace(app.Args)) psi.Arguments = app.Args;
            if (!string.IsNullOrWhiteSpace(app.WorkingDirectory)) psi.WorkingDirectory = app.WorkingDirectory;
            if (app.RunAs) psi.Verb = "runas";

            var proc = Process.Start(psi);
            if (proc == null) return false;

            Log.Info($"launched app={app.Id} path='{app.Path}' pid={proc.Id}");

            if (behavior.FocusTargetAfterLaunch)
                _ = Task.Run(() => FocusTarget(proc, behavior.FocusWaitMs));

            afterLaunch?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("launch failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>直接打开一个文件 / 文件夹：文件走系统默认程序，文件夹交给资源管理器打开该目录。
    /// 不做焦点接管（文件/目录谈不上等输入就绪）；afterLaunch 用于「打开后关面板」等收尾。</summary>
    public static bool LaunchPath(string path, Action? afterLaunch = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            // UseShellExecute 交给 Shell 决定处理程序：文件夹开 Explorer、文件开默认关联应用。
            // 注意：ShellExecuteEx 打开文件/目录时通常由已运行的进程消化（如复用 Explorer），
            // 拿不到新进程句柄，Process.Start 因此返回 null——只要没抛异常就是打开成功，
            // 不能以返回的进程为判据（否则目录会被误判失败、静默吞掉）。
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

            Log.Info($"launched path '{path}'");
            afterLaunch?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("launch path failed: " + ex.Message);
            return false;
        }
    }

    private static void FocusTarget(Process proc, int waitMs)
    {
        try
        {
            proc.WaitForInputIdle(Math.Clamp(waitMs, 200, 3000));

            var rounds = Math.Clamp(waitMs / 100, 1, 30);
            for (var i = 0; i < rounds; i++)
            {
                proc.Refresh();
                var h = proc.MainWindowHandle;
                if (h != IntPtr.Zero)
                {
                    SetForegroundWindow(h);
                    Log.Info("focus moved to launched app window");
                    return;
                }

                Thread.Sleep(100);
            }
        }
        catch (Exception ex)
        {
            Log.Error("focus target failed: " + ex.Message);
        }
    }
}
