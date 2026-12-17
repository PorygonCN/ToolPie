using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using static ToolPie.Native.Win32;

namespace ToolPie.Views;

/// <summary>
/// 透明纯色背景（锐利直透，无磨砂）：把一块带 alpha 的 CompositionColorBrush 挂到窗口的
/// backdrop 槽位（ICompositionSupportsSystemBackdrop.SystemBackdrop），Windows 合成器据此把
/// 窗后的内容（桌面 / 游戏）逐像素透过窗口。alpha=255 时等价于不透明实心色（此前的实心面板观感不变）。
///
/// 配方与微软 PowerToys / WinUIEx TransparentTintBackdrop / DevWinUI TransparentBackdrop 一致，生产验证过：
///   1. 带 alpha 的 WUC 颜色画刷 → backdrop 槽位（画刷 alpha = 整窗透出率）；
///   2. DWM 开启「模糊后台」+ 0 边距扩展客户区（DwmEnableBlurBehindWindow + DwmExtendFrameIntoClientArea）——
///      关键的一步：它让 DWM 真正去采样窗口背后的内容，画刷的 alpha 才有「窗外内容」可混；
///   3. 消息子类挡住 WM_ERASEBKGND（默认系统擦除会铺主题色，把透明区域变白/黑）；
///      并监听 WM_DWMCOMPOSITIONCHANGED 重挂 DWM 配置（合成器重启后失效要重做）。
///
/// 它和 TunableAcrylicBackdrop 互补：acrylic = 直透 + 磨砂，本类 = 直透 + 纯色，共用「能看见窗后」的合成管线。
/// </summary>
public sealed class TranslucentTintBackdrop : SystemBackdrop
{
    // WUC 合成器复用同一个（OnTargetConnected 在 XAML UI 线程执行，惰性创建一次即够）
    private static readonly object _compositorLock = new();
    private static Windows.UI.Composition.Compositor? _compositor;
    private static IntPtr _dispatcherQueueController;

    private static Windows.UI.Composition.Compositor Compositor
    {
        get
        {
            if (_compositor != null) return _compositor;
            EnsureDispatcherQueueController();   // WUC 要求线程有 DispatcherQueue（WinUIEx 同款前置）
            lock (_compositorLock)
            {
                _compositor ??= new Windows.UI.Composition.Compositor();
            }
            return _compositor;
        }
    }

    /// <summary>当前线程没有 DispatcherQueue 时手动建一个（COM STA），否则 new Compositor 会抛异常。</summary>
    private static void EnsureDispatcherQueueController()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() != null || _dispatcherQueueController != IntPtr.Zero)
            return;

        var options = new DispatcherQueueOptions
        {
            dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
            threadType = 2,    // DQTYPE_THREAD_CURRENT
            apartmentType = 2, // DQTAT_COM_STA
        };
        CreateDispatcherQueueController(options, out _dispatcherQueueController);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        internal int dwSize;
        internal int threadType;
        internal int apartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(
        DispatcherQueueOptions options, out IntPtr dispatcherQueueController);

    private readonly Color _color;
    private readonly IntPtr _hwnd;
    private Windows.UI.Composition.CompositionBrush? _brush;
    private SUBCLASSPROC? _subclassProc;   // 字段持有委托引用：SetWindowSubclass 只弱引用，不持有会被 GC
    private readonly UIntPtr _subclassId = new(0x5440);
    private IntPtr _eraseBrush;            // WM_ERASEBKGND 用黑色刷
    private IntPtr _eraseRegion;           // DWM 采样区域，dispose 时回收

    /// <param name="color">RGBA 颜色；alpha（0..255）即整窗透出率。</param>
    /// <param name="hwnd">顶层窗口句柄（DWM 配置与子类化目标）。</param>
    public TranslucentTintBackdrop(Color color, IntPtr hwnd)
    {
        _color = color;
        _hwnd = hwnd;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        ConfigureDwm();
        InstallSubclass();

        _brush = Compositor.CreateColorBrush(_color);
        connectedTarget.SystemBackdrop = _brush;
        TranslucentState.Active = true;
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);

        UninstallSubclass();
        // 只摘自己挂上的画刷：连接顺序不定时可能已换上新的 backdrop，不能误清
        if (disconnectedTarget.SystemBackdrop == _brush)
            disconnectedTarget.SystemBackdrop = null;
        _brush?.Dispose();
        _brush = null;
        TranslucentState.Active = false;

        if (_eraseBrush != IntPtr.Zero) { DeleteObject(_eraseBrush); _eraseBrush = IntPtr.Zero; }
        if (_eraseRegion != IntPtr.Zero) { DeleteObject(_eraseRegion); _eraseRegion = IntPtr.Zero; }
    }

    private void ConfigureDwm()
    {
        if (_hwnd == IntPtr.Zero) return;

        var margins = new MARGINS();
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);
        var blur = new DWM_BLURBEHIND
        {
            dwFlags = DWM_BB_ENABLE | DWM_BB_BLURREGION,
            fEnable = true,
            // 1×1 采样区域：开启 DWM 后台采样但几乎不产生磨砂，事后按像素直透窗外
            hRgnBlur = _eraseRegion != IntPtr.Zero ? _eraseRegion : (_eraseRegion = CreateRectRgn(-2, -2, -1, -1)),
            fTransitionOnMaximized = false,
        };
        DwmEnableBlurBehindWindow(_hwnd, ref blur);
    }

    private void InstallSubclass()
    {
        if (_hwnd == IntPtr.Zero || _subclassProc != null) return;
        _subclassProc = SubclassProc;
        SetWindowSubclass(_hwnd, _subclassProc, _subclassId, UIntPtr.Zero);
    }

    private void UninstallSubclass()
    {
        if (_hwnd == IntPtr.Zero || _subclassProc == null) return;
        RemoveWindowSubclass(_hwnd, _subclassProc, _subclassId);
        _subclassProc = null;
    }

    private IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        UIntPtr uIdSubclass, UIntPtr dwRefData)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                // 用黑色填充客户区并声称已处理：跳过系统默认擦除，透明区域不会露出主题底色/白/黑闪
                if (_eraseBrush == IntPtr.Zero) _eraseBrush = CreateSolidBrush(0);
                if (GetClientRect(hWnd, out var rect))
                    FillRect(wParam, ref rect, _eraseBrush);
                return new IntPtr(1);

            case WM_DWMCOMPOSITIONCHANGED:
                // 合成器重启/DPC 变化后 DWM 后台采样会失效，重新挂一遍
                ConfigureDwm();
                return IntPtr.Zero;

            default:
                return DefSubclassProc(hWnd, msg, wParam, lParam);
        }
    }
}