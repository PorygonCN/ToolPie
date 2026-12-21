using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using ToolPie.Config;
using ToolPie.Core.Update;
using ToolPie.Native;
using ToolPie.Services;
using ToolPie.Views;
using static ToolPie.Native.Win32;

namespace ToolPie;

public partial class App : Application
{
    private ConfigService? _config;
    private NativeMessageWindow? _msgWindow;
    private HotkeyService? _hotkeys;
    private SettingsWindow? _settings;
    private ConfigWatcher? _watcher;
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private DispatcherQueue? _uiQueue;
    private string? _pendingUpdateUrl;
    private bool _updating;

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
        // 开机自启：配置是唯一事实源，启动时把配置值同步到注册表（幂等，值一致则不写）
        StartupService.Sync(_config.Window.Behavior.AutoStart);

        var cfg = _config.Window;
        _msgWindow = NativeMessageWindow.Start(w =>
        {
            var hk = new HotkeyService(w.Handle);
            var ok = hk.Register(cfg.Hotkey.Primary, cfg.Hotkey.Backup);
            _hotkeys = hk;
            Log.Info($"register hotkey primary={cfg.Hotkey.Primary} backup={cfg.Hotkey.Backup} ok={ok} err={hk.LastError}");

            var tray = new TrayIcon(w);
            tray.LeftClick += () => Ui(() => OnTrayLeftClick());
            tray.MenuItemClicked += id => Ui(() => OnTrayMenu(id));
            tray.BalloonClicked += () => Ui(() => OnBalloonClicked());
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
        _msgWindow.HotkeyReloadRequested += (primary, backup) =>
        {
            // 必须在消息线程内调用 RegisterHotKey；新值随消息带来，不跨线程读共享配置（无竞态）
            var ok = _hotkeys?.Register(primary, backup) ?? false;
            Log.Info($"hotkey re-registered on message thread to '{primary}' ok={ok}");
        };

        _overlay = new OverlayWindow(_config.Window, _config.Widget, _config.Apps, _config.Canvas);
        Log.Info("overlay window created");

        if (_config.Window.Config.HotReload)
        {
            _watcher = new ConfigWatcher(ConfigService.ConfigDir, _config.Window.Config.HotReloadDebounceMs);
            _watcher.Changed += file => Ui(() => OnConfigFileChanged(file));
            Log.Info("config watcher started: " + ConfigService.ConfigDir);
        }

        // 自动检查更新（可配置关闭）：静默查 GitHub 发布页，仅在发现新版本时按模式提醒或自动更新
        if (_config.Window.Update.CheckOnStartup)
            _ = CheckForUpdateAsync(userInitiated: false);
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
            // 对比「盘上的热键」与「实际已注册的热键」，别和内存 _config 比：
            // 设置窗口改热键时内存早已被改，对比内存必相等 → 永不重载（旧 bug）。
            var primary = next.Window.Hotkey.Primary;
            var backup = next.Window.Hotkey.Backup;
            if (!string.Equals(primary, _hotkeys?.RegisteredPrimary, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(backup, _hotkeys?.RegisteredBackup, StringComparison.OrdinalIgnoreCase))
            {
                _msgWindow?.RequestHotkeyReload(primary, backup); // 切到消息线程执行真正的注册
            }

            _config = next;
            _overlay?.Reload(next.Window, next.Widget, next.Apps, next.Canvas);
            // 设置窗口拿同一份热加载：重建页面数据（保留当前导航页）。
            // 其 _cfg 是指向 App 当前实例的注入器，此后保存也会落在 next 上，不会覆盖 overlay 改动。
            _settings?.RefreshFromConfig();
            // 热加载同样同步自启：手动改 toolpie.json 或设置页保存后配置即事实源
            StartupService.Sync(next.Window.Behavior.AutoStart);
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

        _settings = new SettingsWindow(() => _config!);
        _settings.ConfigSaved += () =>
        {
            Log.Info("settings saved from UI");
            // 覆盖热加载关闭的情况：保存即把配置里的自启值同步到注册表
            StartupService.Sync(_config!.Window.Behavior.AutoStart);
        };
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
            case TrayIcon.MenuAutoStart:
                ToggleAutoStart();
                break;
            case TrayIcon.MenuCheckUpdate:
                _ = CheckForUpdateAsync(userInitiated: true);
                break;
            case TrayIcon.MenuExit:
                Log.Info("exit from tray menu");
                _tray?.Dispose();
                _msgWindow?.Stop();
                Environment.Exit(0);
                break;
        }
    }

    /// <summary>托盘菜单快捷开关：翻转自启。改注册表 + 落盘配置（注册表失败也要落盘，
    /// 配置仍是唯一事实源，下次启动会再同步）。</summary>
    private void ToggleAutoStart()
    {
        if (_config == null) return;

        var wanted = !_config.Window.Behavior.AutoStart;
        _config.Window.Behavior.AutoStart = wanted;
        var actual = StartupService.Sync(wanted);
        try
        {
            ConfigService.SaveAll(_config.Window, _config.Widget, _config.Apps, _config.Canvas);
        }
        catch (Exception ex)
        {
            Log.Error("auto-start config persist failed: " + ex.Message);
        }

        Log.Info($"auto-start toggled to {wanted}, registry={actual}");
        _tray?.ShowBalloon("开机自启",
            actual == wanted
                ? (wanted
                    ? "已开启：登录 Windows 后自动启动 ToolPie"
                    : "已关闭：登录后不再自动启动 ToolPie")
                : "注册表写入失败，开机自启未生效（详见日志）",
            actual == wanted ? NIIF_INFO : NIIF_ERROR);
    }

    /// <summary>检查更新。userInitiated=false（启动静默）时无新版本不打扰；
    /// =true（托盘「检查更新」手动触发）时无论结果都弹气泡反馈。</summary>
    private async Task CheckForUpdateAsync(bool userInitiated)
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var info = await FetchLatestOrNullAsync();
            if (info == null)
            {
                if (userInitiated)
                    _tray?.ShowBalloon("检查更新失败", "无法访问 GitHub（网络或仓库异常），详见日志", NIIF_ERROR);
                return;
            }

            var current = Version.TryParse(AppInfo.Version, out var cv) ? cv : new Version(0, 0, 0);
            if (UpdateCheck.IsNewer(info, current))
            {
                Log.Info($"update available: tag={info.Tag} current={AppInfo.Version}");
                if (_config!.Window.Update.Mode == "auto")
                {
                    await RunAutoUpdateAsync(info);
                }
                else
                {
                    _pendingUpdateUrl = info.ReleaseUrl;
                    _tray?.ShowBalloon("发现新版本 " + info.Tag,
                        "点击此通知前往 GitHub 发布页下载更新（当前 v" + AppInfo.Version + "）", NIIF_INFO);
                }
                return;
            }

            Log.Info($"update check: up to date (v{AppInfo.Version}, latest {info.Tag})");
            if (userInitiated)
                _tray?.ShowBalloon("已是最新版本", "当前 v" + AppInfo.Version + " 已是最新版", NIIF_INFO);
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>自动模式：下载最新发布资产 → 拉起后台更新脚本 → 退出本进程。</summary>
    private async Task RunAutoUpdateAsync(UpdateInfo info)
    {
        _tray?.ShowBalloon("发现新版本 " + info.Tag, "正在后台下载更新，完成后自动重启…", NIIF_INFO);
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "ToolPie-update");
            var newExe = await UpdateService.DownloadAssetAsync(info, tmp);
            if (newExe == null)
            {
                Log.Error("auto-update download failed or bad file");
                _tray?.ShowBalloon("更新下载失败", "下载内容校验未通过，请到 GitHub 发布页手动下载", NIIF_ERROR);
                return;
            }

            UpdateService.LaunchUpdater(newExe, StartupService.StartupTargetPath());
            Log.Info("auto-update: updater launched, exiting current instance");
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            Log.Error("auto-update failed: " + ex.Message);
            _tray?.ShowBalloon("更新失败", "自动更新出错，请到 GitHub 发布页手动下载：\n" + ex.Message, NIIF_ERROR);
        }
    }

    private async Task<UpdateInfo?> FetchLatestOrNullAsync()
    {
        try
        {
            return await UpdateService.FetchLatestAsync();
        }
        catch (Exception ex)
        {
            Log.Warn("update check failed: " + ex.Message);
            return null;
        }
    }

    /// <summary>点托盘气泡：若这是「发现新版本」提醒则打开对应发布页。</summary>
    private void OnBalloonClicked()
    {
        var url = _pendingUpdateUrl;
        if (string.IsNullOrEmpty(url)) return;
        _pendingUpdateUrl = null;
        Log.Info("open update page from balloon click: " + url);
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("open update page failed: " + ex.Message);
        }
    }
}
