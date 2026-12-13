using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ToolPie.Config;
using ToolPie.Native;
using ToolPie.Services;
using ToolPie.Views;

namespace ToolPie;

public partial class App : Application
{
    private ConfigService? _config;
    private NativeMessageWindow? _msgWindow;
    private HotkeyService? _hotkeys;
    private string _hotkeyPrimary = "";
    private SettingsWindow? _settings;
    private ConfigWatcher? _watcher;
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private DispatcherQueue? _uiQueue;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 全局异常兜底：先记日志再尝试继续，避免无声崩溃/白屏
        UnhandledException += (_, e) =>
        {
            Log.Error("UNHANDLED EXCEPTION: " + e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("DOMAIN UNHANDLED: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("UNOBSERVED TASK EXCEPTION: " + e.Exception);
            e.SetObserved();
        };

        Log.SessionStart("ToolPie start");
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        _config = ConfigService.Load();

        var cfg = _config.Window;
        _hotkeyPrimary = cfg.Hotkey.Primary;
        _msgWindow = NativeMessageWindow.Start(w =>
        {
            var hk = new HotkeyService(w.Handle);
            var ok = hk.Register(cfg.Hotkey.Primary, cfg.Hotkey.Backup);
            _hotkeys = hk;
            Log.Info($"register hotkey primary={cfg.Hotkey.Primary} backup={cfg.Hotkey.Backup} ok={ok} err={hk.LastError}");

            var tray = new TrayIcon(w);
            tray.LeftClick += () => Ui(() => OnTrayLeftClick());
            tray.MenuItemClicked += id => Ui(() => OnTrayMenu(id));
            _tray = tray;
        });

        _msgWindow.HotKeyPressed += id => Ui(() =>
        {
            Log.Info($"WM_HOTKEY id={id}");
            if (_overlay == null) return;
            if (_config!.Window.Behavior.ToggleOnHotkey) _overlay.Toggle();
            else _overlay.Show();
        });
        _msgWindow.TrayMouseEvent += msg => Log.Info($"tray mouse msg=0x{msg:X}");
        // 单例：第二个实例启动时，这里被通知唤出面板
        _msgWindow.ShowRequested += () => Ui(() =>
        {
            Log.Info("activate requested from second instance");
            _overlay?.Show();
        });
        _msgWindow.HotkeyReloadRequested += () =>
        {
            // 必须在消息线程内调用 RegisterHotKey
            var ok = _hotkeys?.Register(_config!.Window.Hotkey.Primary, _config!.Window.Hotkey.Backup) ?? false;
            Log.Info($"hotkey re-registered on message thread to '{_config!.Window.Hotkey.Primary}' ok={ok}");
        };

        _overlay = new OverlayWindow(_config.Window, _config.Widget, _config.Apps, _config.Canvas);
        Log.Info("overlay window created");

        if (_config.Window.Config.HotReload)
        {
            _watcher = new ConfigWatcher(ConfigService.ConfigDir, _config.Window.Config.HotReloadDebounceMs);
            _watcher.Changed += file => Ui(() => OnConfigFileChanged(file));
            Log.Info("config watcher started: " + ConfigService.ConfigDir);
        }

        RunSelfTestIfRequested();
    }

    /// <summary>
    /// 自测模式（环境变量 TOOLPIE_SELFTEST_HOTKEY=1）：直接向消息窗口投 WM_HOTKEY 两次，
    /// 验证「消息线程收到 → 切回 UI 线程 → 面板显示/隐藏」整条链路，不依赖合成按键。
    /// </summary>
    private void RunSelfTestIfRequested()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("TOOLPIE_SELFTEST_HOTKEY"), "1", StringComparison.Ordinal))
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(1500);
            _msgWindow?.SimulateHotkey();              // 第一次：应显示
            await Task.Delay(1500);
            Log.Info($"selftest hotkey: after show visible={_overlay?.IsOverlayVisible}");

            await Task.Delay(2500);                    // 留给测试窗口做尺寸/样式测量
            _msgWindow?.SimulateHotkey();              // 第二次：应隐藏（toggle）
            await Task.Delay(1500);
            Log.Info($"selftest hotkey: after toggle visible={_overlay?.IsOverlayVisible}");
        });
    }

    private void OnConfigFileChanged(string file)
    {
        Log.Info("config file changed: " + Path.GetFileName(file));

        // 热加载前完整校验：有错则保留当前有效配置，绝不应用坏配置（与 Windows Terminal 一致）
        if (!ConfigService.TryLoadForReload(out var next, out var errors) || next == null)
        {
            var detail = string.Join("；", errors);
            Log.Warn("config reload rejected (keeping previous): " + detail);
            _tray?.ShowBalloon("配置未生效", "toolpie.json 有错误，已保留原配置：" + detail);
            return;
        }

        try
        {
            if (!string.Equals(next.Window.Hotkey.Primary, _config!.Window.Hotkey.Primary, StringComparison.OrdinalIgnoreCase))
            {
                _hotkeyPrimary = next.Window.Hotkey.Primary;
                _msgWindow?.RequestHotkeyReload(); // 切到消息线程执行真正的注册
            }

            _config = next;
            _overlay?.Reload(next.Window, next.Widget, next.Apps, next.Canvas);
            Log.Info("config reloaded from validated file");
        }
        catch (Exception ex)
        {
            Log.Error("reload failed: " + ex.Message);
        }
    }

    private void OpenSettings()
    {
        if (_settings != null)
        {
            _settings.Activate();
            return;
        }

        _settings = new SettingsWindow(_config!);
        _settings.ConfigSaved += () => Log.Info("settings saved from UI");
        // 取消设置：内存已回滚到盘上值，让 overlay 也同步这份回滚
        _settings.ConfigDismissed += () => _overlay?.Reload(
            _config!.Window, _config!.Widget, _config!.Apps, _config.Canvas);
        _settings.Closed += (_, _) => _settings = null;
    }

    /// <summary>把消息线程的事件切回 UI 线程执行。</summary>
    private void Ui(Action action)
    {
        if (_uiQueue == null) action();
        else _uiQueue.TryEnqueue(() => action());
    }

    private void OnTrayLeftClick()
    {
        if (_overlay == null || _config == null) return;

        switch (_config.Window.Behavior.TrayClickAction)
        {
            case "none":
                break;
            case "show":
                _overlay.Show();
                break;
            default:
                if (_config.Window.Behavior.TrayToggleFollowsHotkeySetting && !_config.Window.Behavior.ToggleOnHotkey)
                    _overlay.Show();
                else
                    _overlay.Toggle();
                break;
        }
    }

    private void OnTrayMenu(int id)
    {
        switch (id)
        {
            case TrayIcon.MenuShow:
                _overlay?.Show();
                break;
            case TrayIcon.MenuSettings:
                OpenSettings();
                break;
            case TrayIcon.MenuExit:
                Log.Info("exit from tray menu");
                _tray?.Dispose();
                _msgWindow?.Stop();
                Environment.Exit(0);
                break;
        }
    }
}
