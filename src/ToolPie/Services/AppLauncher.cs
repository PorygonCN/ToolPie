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

            Log.Write($"launched app={app.Id} path='{app.Path}' pid={proc.Id}");

            if (behavior.FocusTargetAfterLaunch)
                _ = Task.Run(() => FocusTarget(proc, behavior.FocusWaitMs));

            afterLaunch?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("launch failed: " + ex.Message);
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
                    Log.Write("focus moved to launched app window");
                    return;
                }

                Thread.Sleep(100);
            }
        }
        catch (Exception ex)
        {
            Log.Write("focus target failed: " + ex.Message);
        }
    }
}
