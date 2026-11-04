using System;
using System.IO;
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
    private OverlappedPresenter _presenter = null!;   // 按窗口模式切换（非只读：Reload 会重建）
    private CanvasHost _canvas;
    private CanvasFile _canvasFile = new();
    private AppsConfig _apps = new();
    private IntPtr _prevFocus = IntPtr.Zero;
    private bool _backdropApplied;
    private bool _exApplied;
    private int _appliedEx;
    private bool _rectApplied;
    private RECT _lastRect;

    public bool IsOverlayVisible => _appWindow != null && _appWindow.IsVisible;

    public event Action? RequestClose;

    public OverlayWindow(WindowConfig config, AppsConfig apps, CanvasFile canvas)
    {
        InitializeComponent();

        _config = config;
        _apps = apps;
        _canvasFile = canvas;
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        _appWindow.IsShownInSwitchers = false;
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
        if (File.Exists(iconPath)) _appWindow.SetIcon(iconPath);
        ExtendsContentIntoTitleBar = true;

        ApplyTheme();
        ApplyPresenter();

        // 毛玻璃不在构造期挂：DesktopAcrylicBackdrop 首次生效时 DWM 才建合成资源，
        // 会把首次唤出拖到秒级。改为窗口先显示、随后再挂（见 EnsureBackdrop）。

        _canvas = new CanvasHost(config, apps, canvas.Widgets, PersistCanvas);
        _canvas.CloseRequested += () => Hide();
        Root.Children.Add(_canvas);
    }

    /// <summary>配置热加载后重建画布（沿用同一窗口）。</summary>
    public void Reload(WindowConfig config, AppsConfig apps, CanvasFile canvas)
    {
        var modeChanged = _config.WindowMode != config.WindowMode;
        _config = config;
        _apps = apps;           // 热重载后拖拽/排序要写这份新文件（连同应用库一起落盘）
        _canvasFile = canvas;
        ApplyTheme();
        if (modeChanged) ApplyPresenter();
        Root.Children.Remove(_canvas);
        _canvas = new CanvasHost(config, apps, canvas.Widgets, PersistCanvas);
        _canvas.CloseRequested += () => Hide();
        Root.Children.Add(_canvas);
        EnsureBackdrop();
        if (_appWindow.IsVisible) ApplyFrame();
        Log.Write("overlay reloaded from config");
    }

    /// <summary>把配置里的主题（dark/light/system）落到窗口的 XAML 主题。</summary>
    private void ApplyTheme()
    {
        Root.RequestedTheme = _config.Theme switch
        {
            "light" => ElementTheme.Light,
            "system" => ElementTheme.Default,
            _ => ElementTheme.Dark,
        };
    }

    /// <summary>按窗口模式重建 presenter：
    /// fullscreen = 无边框不可调铺满；borderless = 无边框浮窗（可调大小、空白处可拖动）；
    /// windowed = 带系统标题栏的常规窗口（可调/可最大化）。</summary>
    private void ApplyPresenter()
    {
        _presenter = _config.WindowMode switch
        {
            "borderless" => CreatePresenter(resizable: true, bordered: false),
            "windowed" => CreatePresenter(resizable: true, bordered: true),
            _ => CreatePresenter(resizable: false, bordered: false),
        };
        ExtendsContentIntoTitleBar = _config.WindowMode != "windowed";
        _appWindow.SetPresenter(_presenter);
        _rectApplied = false;   // 呈现器切换后位置尺寸需重新推
        Log.Write($"window mode={_config.WindowMode}");
    }

    private static OverlappedPresenter CreatePresenter(bool resizable, bool bordered)
    {
        var p = OverlappedPresenter.Create();
        p.IsResizable = resizable;
        p.IsMaximizable = bordered;
        p.IsMinimizable = resizable;
        p.SetBorderAndTitleBar(bordered, bordered);
        return p;
    }

    /// <summary>拖拽换位/排序后把内存中的最新布局写盘（跳过 watcher，避免无谓重建）。</summary>
    private void PersistCanvas()
    {
        ConfigWatcher.SuppressNext = true;
        ConfigService.SaveAll(_config, _apps, _canvasFile);
        Log.Write("overlay layout persisted");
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
            // 每次唤出都重推一次（force）：alt+tab 或点过别的窗口后，Z 序会掉下来
            ApplyFrame(force: true);
            EnsureBackdrop();
            RaiseToTopOnce();
            Activate();
            EnsureForeground();     // Activate 抢不到前台时（如从托盘唤起）补强制取焦

            // 默认不补顶：反复置顶会和任务栏/Explorer 来回抢 Z 序，是闪烁的直接来源。
            // 确有全屏应用抢前台时再由配置打开（有界次数 + 仅在真的被顶掉时补）。
            if (_config.Behavior.ResistFullscreenApps)
                ReapplyFrame(times: 3, delayMs: 300);
            Log.Write($"Show() done, IsVisible={_appWindow.IsVisible} hwnd=0x{_hwnd:X}");
        }
        catch (Exception ex)
        {
            Log.Write("Show() exception: " + ex);
        }
    }

    /// <summary>把 Z 序提到最前一次：只改 Z 序（NOMOVE/NOSIZE/NOACTIVATE），
    /// 不动位置尺寸也不抢焦点。闪烁来自「反复推」，单次提升不会争抢。</summary>
    private void RaiseToTopOnce()
    {
        if (!_config.Behavior.TopmostOnShow) return;

        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOSENDCHANGING);
    }

    /// <summary>确认窗口真的在前台：从托盘唤起时前台是任务栏，任务栏会盖在面板上，
    /// 必须把焦点抢过来（点一次别处才恢复就是这个原因）。最多补两次，不做循环。</summary>
    private async void EnsureForeground(int attempts = 2)
    {
        for (var i = 0; i < attempts; i++)
        {
            if (i > 0) await Task.Delay(120);
            if (!_appWindow.IsVisible) return;
            if (GetForegroundWindow() == _hwnd) return;

            var ok = ForceForeground(_hwnd);
            Log.Write($"ensure foreground attempt {i + 1}: ok={ok} fg=0x{GetForegroundWindow():X} hwnd=0x{_hwnd:X}");
        }
    }

    public void Hide(bool restoreFocus = true)
    {
        SaveOverlayRectIfFloating();
        _appWindow.Hide();
        _rectApplied = false;   // 下次唤出重新推一遍（Z 序与位置都可能已失效）
        if (restoreFocus && _prevFocus != IntPtr.Zero)
            SetForegroundWindow(_prevFocus);
    }

    /// <summary>浮窗模式下收敛窗口矩形到 UiStateStore，下次唤出原样恢复。</summary>
    private void SaveOverlayRectIfFloating()
    {
        if (_config.WindowMode == "fullscreen") return;
        if (!_appWindow.IsVisible) return;
        GetWindowRect(_hwnd, out var r);
        if (r.Width <= 0 || r.Height <= 0) return;
        UiStateStore.OverlayRect = new[] { r.Left, r.Top, r.Width, r.Height };
        UiStateStore.Save();
    }

    public void Toggle(bool restoreFocus = true)
    {
        if (IsOverlayVisible) Hide(restoreFocus);
        else Show();
    }

    /// <summary>把窗口强制铺到所在显示器，并保证 TOPMOST + 工具窗样式。
    /// 关键：整个过程必须「幂等且静止」——重复设置 WS_EX_TOPMOST 会让窗口退出再重进
    /// topmost 列表，与任务栏来回争 Z 序就是这么抖出来的（截图类遮罩只设一次，所以稳定）。</summary>
    private void ApplyFrame(bool force = false)
    {
        // 非全屏模式（无边框浮窗/常规窗口）：按持久化的窗口矩形摆放，不铺满屏幕
        if (_config.WindowMode != "fullscreen")
        {
            ApplyFloating(force);
            return;
        }

        var rect = GetMonitorRect(_hwnd, _config.Canvas.BoundsSource == "workArea");
        var exclusive = _config.Behavior.FullscreenMode == "exclusive";

        // 1) 扩展样式只在目标值变化时写：重复写 WS_EX_TOPMOST 会让窗口退出再重进 topmost 列表
        var wantEx = exclusive ? 0 : (WS_EX_TOPMOST | WS_EX_TOOLWINDOW);
        if (!_exApplied || _appliedEx != wantEx)
        {
            SetWindowLongPtrSafe(_hwnd, GWL_EXSTYLE, new nint(wantEx));
            // 独占模式不能带 TOOLWINDOW（否则 Shell 不把它当全屏应用、任务栏不让位），
            // 改用隐藏 owner：owned 顶层窗口既不进任务栏也不进 Alt-Tab。
            SetWindowLongPtrSafe(_hwnd, GWLP_HWNDPARENT, exclusive ? HiddenOwner.Handle : IntPtr.Zero);
            _appliedEx = wantEx;
            _exApplied = true;
            force = true;
        }

        // 2) 位置尺寸没变化就不要再推，避免和 Explorer/任务栏互相顶
        if (!force && _rectApplied && SameRect(_lastRect, rect)) return;

        // 3) 独占全屏用 HWND_TOP（普通 Z 序，靠前台激活让 Shell 让开任务栏）；否则 HWND_TOPMOST
        var insertAfter = exclusive ? HWND_TOP : HWND_TOPMOST;

        // 不抢前台（NOACTIVATE），也不重复 SHOWWINDOW —— 两者都会触发重绘与焦点反弹
        SetWindowPos(_hwnd, insertAfter, rect.Left, rect.Top, rect.Width, rect.Height,
            SWP_NOACTIVATE | SWP_FRAMECHANGED);
        _lastRect = rect;
        _rectApplied = true;

        // 补偿窗口边框，让「客户区」真正等于整个可用区域（否则会被几像素边框吃掉）
        for (var i = 0; i < 3; i++)
        {
            GetClientRect(_hwnd, out var client);
            var frameX = rect.Width - client.Width;
            var frameY = rect.Height - client.Height;
            if (frameX == 0 && frameY == 0) break;

            SetWindowPos(_hwnd, insertAfter,
                rect.Left - frameX / 2, rect.Top - frameY / 2,
                rect.Width + frameX, rect.Height + frameY,
                SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
    }

    /// <summary>浮窗模式（无边框/常规窗口）：恢复上次保存的窗口矩形，无记录则在工作区居中 72%；
    /// 保持 TOPMOST + 工具窗样式。尺寸/位置在 Hide 时收敛到 UiStateStore，下次唤出原样恢复。</summary>
    private void ApplyFloating(bool force)
    {
        var wantEx = WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
        if (!_exApplied || _appliedEx != wantEx)
        {
            SetWindowLongPtrSafe(_hwnd, GWL_EXSTYLE, new nint(wantEx));
            SetWindowLongPtrSafe(_hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
            _appliedEx = wantEx;
            _exApplied = true;
            force = true;
        }

        var r = ResolveFloatingRect();
        var work = GetMonitorRect(_hwnd, true);
        var w = Math.Clamp(r.Width, 260, Math.Max(260, work.Width));
        var h = Math.Clamp(r.Height, 160, Math.Max(160, work.Height));
        // 收进可用区域：保证窗口大部分可见，防止拖出屏后找不回
        var x = Math.Clamp(r.Left, work.Left - w + 120, work.Right - 120);
        var y = Math.Clamp(r.Top, work.Top - h + 60, work.Bottom - 60);
        var rect = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };

        if (!force && _rectApplied && SameRect(_lastRect, rect)) return;
        SetWindowPos(_hwnd, HWND_TOPMOST, rect.Left, rect.Top, rect.Width, rect.Height,
            SWP_NOACTIVATE | SWP_FRAMECHANGED);
        _lastRect = rect;
        _rectApplied = true;
    }

    private RECT ResolveFloatingRect()
    {
        if (UiStateStore.OverlayRect is { Length: 4 } a && a[2] >= 260 && a[3] >= 160)
            return new RECT { Left = a[0], Top = a[1], Right = a[0] + a[2], Bottom = a[1] + a[3] };

        var work = GetMonitorRect(_hwnd, true);
        var w = (int)(work.Width * 0.72);
        var h = (int)(work.Height * 0.72);
        var x = work.Left + (work.Width - w) / 2;
        var y = work.Top + (work.Height - h) / 2;
        return new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    private static bool SameRect(RECT a, RECT b)
        => a.Left == b.Left && a.Top == b.Top && a.Width == b.Width && a.Height == b.Height;

    /// <summary>仅当确实被别的窗口顶掉时才补一次，且次数有界；
    /// 盲目的重复置顶正是闪烁来源，因此默认关闭（见 Behavior.ResistFullscreenApps）。</summary>
    private async void ReapplyFrame(int times, int delayMs)
    {
        for (var i = 0; i < times; i++)
        {
            await Task.Delay(delayMs);
            if (!_appWindow.IsVisible) return;
            if (IsTopmostNow()) return;          // 还在最顶就别再推
            ApplyFrame(force: true);
        }
    }

    /// <summary>Z 序里上面还有窗口（如被全屏应用顶掉）才需要补顶。</summary>
    private bool IsTopmostNow() => GetWindow(_hwnd, GW_HWNDPREV) == IntPtr.Zero;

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
        // 无边框浮窗：没有标题栏可拖，空白处按下时交给系统 caption 拖动（移动整窗）
        if (_config.WindowMode == "borderless")
        {
            if (FindParent<LauncherWidget>(e.OriginalSource as DependencyObject) != null) return;
            ReleaseCapture();
            SendMessage(_hwnd, WM_NCLBUTTONDOWN, new nint(HTCAPTION), IntPtr.Zero);
            return;
        }

        if (!_config.Behavior.CloseOnBlankClick) return;

        // 命中程序框内部（含按钮与框内空白）不算空白：那片区域要留给拖动/排序
        if (FindParent<LauncherWidget>(e.OriginalSource as DependencyObject) != null) return;

        Hide();
        RequestClose?.Invoke();
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d);
        }
        return null;
    }
}
