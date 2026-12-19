using System;
using System.IO;
using System.Runtime.InteropServices;
using ToolPie.Native;
using static ToolPie.Native.Win32;

namespace ToolPie.Services;

/// <summary>托盘图标 + 原生右键菜单（WinUI 无内置托盘控件）。</summary>
public sealed class TrayIcon : IDisposable
{
    public const int MenuShow = 1001;
    public const int MenuSettings = 1002;
    public const int MenuExit = 1003;
    public const int MenuAutoStart = 1004;
    public const int MenuCheckUpdate = 1005;

    private readonly NativeMessageWindow _msgWindow;
    private readonly IntPtr _icon;
    private bool _added;

    public event Action? LeftClick;
    public event Action<int>? MenuItemClicked;
    public event Action? BalloonClicked;

    public TrayIcon(NativeMessageWindow msgWindow)
    {
        _msgWindow = msgWindow;
        _msgWindow.TrayMouseEvent += OnTrayMouse;
        _msgWindow.MenuItemClicked += id => MenuItemClicked?.Invoke(id);

        _icon = LoadAppIcon();
        Add();
    }

    /// <summary>加载应用图标（icons/app.ico），失败回退系统默认应用图标。</summary>
    private static IntPtr LoadAppIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
        var icon = File.Exists(iconPath)
            ? LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE)
            : IntPtr.Zero;
        return icon != IntPtr.Zero ? icon : LoadIcon(IntPtr.Zero, new IntPtr(IDI_APPLICATION));
    }

    private void Add()
    {
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _msgWindow.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
            uCallbackMessage = TRAY_CALLBACK,
            hIcon = _icon,
            szTip = "ToolPie",
            szInfo = "",
            szInfoTitle = "",
        };

        Shell_NotifyIcon(NIM_ADD, ref data);
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
        _added = true;
    }

    /// <summary>托盘气泡提示（配置错误等场景）。标题/内容由 Shell 截断到固定缓冲区。</summary>
    public void ShowBalloon(string title, string message, uint infoFlags = NIIF_ERROR)
    {
        if (!_added) return;
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _msgWindow.Handle,
            uID = 1,
            uFlags = NIF_INFO,
            szInfoTitle = title,
            szInfo = message,
            dwInfoFlags = infoFlags,
            uTimeoutOrVersion = 5000,
        };
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private void OnTrayMouse(uint mouseMsg)
    {
        if (mouseMsg == WM_LBUTTONUP)
        {
            LeftClick?.Invoke();
        }
        else if (mouseMsg == NIN_BALLOONUSERCLICK)
        {
            // 气泡被点击（更新提醒等场景由订阅方处理打开链接）
            BalloonClicked?.Invoke();
        }
        else if (mouseMsg == WM_RBUTTONUP)
        {
            ShowMenu();
        }
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, MF_STRING, MenuShow, "显示面板");
        AppendMenu(menu, MF_STRING, MenuSettings, "打开设置");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, "");
        // 每次弹菜单都重查注册表实际状态，勾选与设置页永远一致（注册表是当前生效的事实源）
        AppendMenu(menu, MF_STRING | (StartupService.IsEnabled() ? MF_CHECKED : 0), MenuAutoStart, "开机自启");
        AppendMenu(menu, MF_STRING, MenuCheckUpdate, "检查更新");
        AppendMenu(menu, MF_SEPARATOR, IntPtr.Zero, "");
        AppendMenu(menu, MF_STRING, MenuExit, "退出");

        GetCursorPos(out var pt);

        // 弹原生菜单前必须先抢前台，否则点外面不消失
        SetForegroundWindow(_msgWindow.Handle);
        const uint flags = TPM_LEFTALIGN | TPM_RIGHTBUTTON | TPM_RETURNCMD;
        var cmd = TrackPopupMenu(menu, flags, pt.X, pt.Y, 0, _msgWindow.Handle, IntPtr.Zero);
        if (cmd != 0)
            MenuItemClicked?.Invoke((int)cmd);

        DestroyMenu(menu);
    }

    public void Dispose()
    {
        if (!_added) return;
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _msgWindow.Handle,
            uID = 1,
            szTip = "",
            szInfo = "",
            szInfoTitle = "",
        };
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _added = false;
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
    }
}
