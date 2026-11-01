using System;
using System.Collections.Generic;
using System.Linq;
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
    private TrayIcon? _tray;
    private OverlayWindow? _overlay;
    private DispatcherQueue? _uiQueue;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log.Write("===== ToolPie start =====");
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        _config = ConfigService.Load();

        var cfg = _config.Window;
        _msgWindow = NativeMessageWindow.Start(w =>
        {
            var hk = new HotkeyService(w.Handle);
            var ok = hk.Register(cfg.Hotkey.Primary, cfg.Hotkey.Backup);
            Log.Write($"register hotkey primary={cfg.Hotkey.Primary} backup={cfg.Hotkey.Backup} ok={ok} err={hk.LastError}");
            _hotkeys = hk;

            var tray = new TrayIcon(w);
            tray.LeftClick += () => Ui(() => OnTrayLeftClick());
            tray.MenuItemClicked += id => Ui(() => OnTrayMenu(id));
            _tray = tray;
        });

        _msgWindow.HotKeyPressed += id => Ui(() =>
        {
            Log.Write($"WM_HOTKEY id={id}");
            if (_overlay == null) return;
            if (_config!.Window.Behavior.ToggleOnHotkey) _overlay.Toggle();
            else _overlay.Show();
        });
        _msgWindow.TrayMouseEvent += msg => Log.Write($"tray mouse msg=0x{msg:X}");

        _overlay = new OverlayWindow(_config.Window, _config.Apps, _config.Canvas);
        Log.Write("overlay window created");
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
                // S5 TODO: open settings window
                _overlay?.Show();
                break;
            case TrayIcon.MenuExit:
                Log.Write("exit from tray menu");
                _tray?.Dispose();
                _msgWindow?.Stop();
                Environment.Exit(0);
                break;
        }
    }
}
