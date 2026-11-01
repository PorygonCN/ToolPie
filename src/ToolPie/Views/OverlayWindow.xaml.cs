using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using ToolPie.Config;
using ToolPie.Native;
using ToolPie.Services;
using WinRT.Interop;
using static ToolPie.Native.Win32;

namespace ToolPie.Views;

/// <summary>顶级置顶全屏面板：S1 阶段先实现「毛玻璃 + 全覆盖 + 置顶 + 不进任务栏」。</summary>
public sealed partial class OverlayWindow : Window
{
    private WindowConfig _config;
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly OverlappedPresenter _presenter;
    private CanvasHost _canvas;
    private IntPtr _prevFocus = IntPtr.Zero;
    private bool _backdropApplied;

    public bool IsOverlayVisible => _appWindow != null && _appWindow.IsVisible;

    public event Action? RequestClose;

    public OverlayWindow(WindowConfig config, AppsConfig apps, CanvasFile canvas)
    {
        InitializeComponent();

        _config = config;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        _appWindow.IsShownInSwitchers = false;
        ExtendsContentIntoTitleBar = true;
        Root.RequestedTheme = ElementTheme.Dark;

        _presenter = OverlappedPresenter.Create();
        _presenter.IsResizable = false;
        _presenter.IsMinimizable = false;
        _presenter.IsMaximizable = false;
        _presenter.SetBorderAndTitleBar(false, false);
        _appWindow.SetPresenter(_presenter);

        // 毛玻璃不在构造期挂：DesktopAcrylicBackdrop 首次生效时 DWM 才建合成资源，
        // 会把首次唤出拖到秒级。改为窗口先显示、随后再挂（见 EnsureBackdrop）。

        _canvas = new CanvasHost(config, apps, canvas.Widgets);
        _canvas.CloseRequested += () => Hide();
        Root.Children.Add(_canvas);
    }

    /// <summary>配置热加载后重建画布（沿用同一窗口）。</summary>
    public void Reload(WindowConfig config, AppsConfig apps, CanvasFile canvas)
    {
        _config = config;
        Root.Children.Remove(_canvas);
        _canvas = new CanvasHost(config, apps, canvas.Widgets);
        _canvas.CloseRequested += () => Hide();
        Root.Children.Add(_canvas);
        EnsureBackdrop();
        if (_appWindow.IsVisible) ApplyFrame();
        Log.Write("overlay reloaded from config");
    }

    /// <summary>按配置挂/摘毛玻璃；只在开关状态变化时动作，避免重复创建合成资源。</summary>
    private void EnsureBackdrop()
    {
        var want = _config.Overlay.Acrylic;
        if (want == _backdropApplied) return;

        SystemBackdrop = want ? new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop() : null;
        _backdropApplied = want;
        Log.Write($"backdrop applied={want}");
    }

    public void Show()
    {
        Log.Write($"Show() called, IsVisible={_appWindow.IsVisible}");
        try
        {
            _prevFocus = GetForegroundWindow();

            // 顺序很关键：先把窗口显示并铺满（此时无毛玻璃，立即可见），
            // 再挂 backdrop —— 否则 DWM 建合成资源的时间会全部算进唤出延迟。
            _appWindow.Show();
            ApplyFrame();
            EnsureBackdrop();
            Activate();

            ReapplyFrame(times: 3, delayMs: 50);
            Log.Write($"Show() done, IsVisible={_appWindow.IsVisible} hwnd=0x{_hwnd:X}");
        }
        catch (Exception ex)
        {
            Log.Write("Show() exception: " + ex);
        }
    }

    public void Hide(bool restoreFocus = true)
    {
        _appWindow.Hide();
        if (restoreFocus && _prevFocus != IntPtr.Zero)
            SetForegroundWindow(_prevFocus);
    }

    public void Toggle(bool restoreFocus = true)
    {
        if (IsOverlayVisible) Hide(restoreFocus);
        else Show();
    }

    /// <summary>把窗口强制铺到所在显示器，并保证 TOPMOST + 工具窗样式。</summary>
    private void ApplyFrame()
    {
        var rect = GetMonitorRect(_hwnd, _config.Canvas.BoundsSource == "workArea");

        const int ex = WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
        SetWindowLongPtrSafe(_hwnd, GWL_EXSTYLE, new nint(ex));

        SetWindowPos(_hwnd, HWND_TOPMOST, rect.Left, rect.Top, rect.Width, rect.Height,
            SWP_FRAMECHANGED | SWP_SHOWWINDOW);

        // 补偿窗口边框，让「客户区」真正等于整个可用区域（否则会被几像素边框吃掉）
        for (var i = 0; i < 3; i++)
        {
            GetClientRect(_hwnd, out var client);
            var frameX = rect.Width - client.Width;
            var frameY = rect.Height - client.Height;
            if (frameX == 0 && frameY == 0) break;

            SetWindowPos(_hwnd, HWND_TOPMOST,
                rect.Left - frameX / 2, rect.Top - frameY / 2,
                rect.Width + frameX, rect.Height + frameY,
                SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        }
    }

    /// <summary>部分全屏应用会每帧把自己抬到前台，间隔重复施加几次抵抗被顶掉。</summary>
    private async void ReapplyFrame(int times, int delayMs)
    {
        for (var i = 0; i < times; i++)
        {
            await Task.Delay(delayMs);
            if (!_appWindow.IsVisible) return;
            ApplyFrame();
        }
    }

    internal static RECT GetMonitorRect(IntPtr hwnd, bool useWorkArea)
    {
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);

        if (GetMonitorInfo(monitor, ref mi))
            return useWorkArea ? mi.rcWork : mi.rcMonitor;

        // 兜底：主屏尺寸
        return new RECT { Left = 0, Top = 0, Right = GetSystemMetrics(SM_CXSCREEN), Bottom = GetSystemMetrics(SM_CYSCREEN) };
    }

    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape && _config.Behavior.CloseOnEscape)
        {
            Hide();
            RequestClose?.Invoke();
        }
    }

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // S1 阶段整屏尚无需区分「空白」：点到背景即关闭，之后由画布决定命中与否
        if (_config.Behavior.CloseOnBlankClick)
        {
            Hide();
            RequestClose?.Invoke();
        }
    }
}
