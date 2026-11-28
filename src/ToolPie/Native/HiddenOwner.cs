using System;
using System.Runtime.InteropServices;
using static ToolPie.Native.Win32;

namespace ToolPie.Native;

/// <summary>
/// 全程不可见的宿主窗口，用作面板的 owner。
/// 用途：F11 式独占全屏时不能给面板加 WS_EX_TOOLWINDOW（Shell 只把「常规应用窗口」
/// 判定为全屏应用并让开任务栏），但不加又会出现在任务栏/Alt-Tab。
/// 给面板设置 owner 后：owned 顶层窗口不进任务栏也不进 Alt-Tab，同时仍是常规窗口。
/// </summary>
public static class HiddenOwner
{
    private const string ClassName = "ToolPie.HiddenOwner";
    private static readonly WndProcDelegate WndProcRef = DefWndProc;
    private static IntPtr _hwnd;

    public static IntPtr Handle
    {
        get
        {
            if (_hwnd != IntPtr.Zero) return _hwnd;

            var wc = new WNDCLASS
            {
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcRef),
                lpszClassName = ClassName,
                hInstance = IntPtr.Zero,
                hbrBackground = IntPtr.Zero,
            };
            RegisterClass(ref wc);

            // 0 尺寸 + 从不 Show：不可见，也不参与用户交互
            _hwnd = CreateWindowEx(
                WS_EX_TOOLWINDOW, ClassName, null, WS_POPUP,
                0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
                Services.Log.Error("create hidden owner failed: " + Marshal.GetLastWin32Error());

            return _hwnd;
        }
    }

    private static IntPtr DefWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => DefWindowProc(hWnd, msg, wParam, lParam);
}
