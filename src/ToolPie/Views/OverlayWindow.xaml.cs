using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using ToolPie.Config;
using ToolPie.Native;
using ToolPie.Services;
using Windows.Foundation;
using WinRT.Interop;
using static ToolPie.Native.Win32;

namespace ToolPie.Views;

/// <summary>顶级置顶全屏面板：S1 阶段先实现「毛玻璃 + 全覆盖 + 置顶 + 不进任务栏」。</summary>
public sealed partial class OverlayWindow : Window
{
    private WindowConfig _config;
    private WidgetStyleConfig _widgetStyle = new();
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private OverlappedPresenter _presenter = null!;   // 按窗口模式切换（非只读：Reload 会重建）
    private CanvasHost _canvas = null!;
    private CanvasFile _canvasFile = new();
    private AppsConfig _apps = new();
    private IntPtr _prevFocus = IntPtr.Zero;
    private bool _exApplied;
    private int _appliedEx;
    private string? _backdropKey;       // backdrop 参数字符串指纹：没变化就跳过重挂
    private bool _rectApplied;          // 全屏模式：位置已推
    private RECT _lastRect;             // 全屏模式：上次位置
    private bool _floatingRectApplied;  // 浮窗模式：初始居中只做一次

    public bool IsOverlayVisible => _appWindow != null && _appWindow.IsVisible;

    public event Action? RequestClose;

    public OverlayWindow(WindowConfig config, WidgetStyleConfig widget, AppsConfig apps, CanvasFile canvas)
    {
        InitializeComponent();

        _config = config;
        _widgetStyle = widget;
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

        // 背景不在构造期挂：backdrop 首次生效时 DWM 才建合成资源，会把首次唤出拖到秒级。
        // 改为窗口先显示、随后再挂（见 EnsureBackdrop）。

        BuildCanvas();
    }

    /// <summary>创建画布并接入 overlay 内的右键菜单 / 编辑回调。</summary>
    private void BuildCanvas()
    {
        _canvas = new CanvasHost(_config, _widgetStyle, _apps, _canvasFile.Widgets, PersistCanvas);
        _canvas.CloseRequested += () => Hide();
        _canvas.CanvasMenuRequested += OnCanvasMenu;
        _canvas.OpenWidgetSettingsRequested += OnOpenWidgetSettings;
        _canvas.AddAppRequested += OnAddApp;
        _canvas.EditAppRequested += OnEditApp;
        _canvas.StatusNotified += s => StatusNotified?.Invoke(s);
        Root.Children.Add(_canvas);
    }

    /// <summary>配置热加载后重建画布（沿用同一窗口）。</summary>
    public void Reload(WindowConfig config, WidgetStyleConfig widget, AppsConfig apps, CanvasFile canvas)
    {
        var modeChanged = _config.WindowMode != config.WindowMode;
        _config = config;
        _widgetStyle = widget;
        _apps = apps;           // 热重载后拖拽/排序要写这份新文件（连同应用库一起落盘）
        _canvasFile = canvas;
        ApplyTheme();
        if (modeChanged) ApplyPresenter();
        Root.Children.Remove(_canvas);
        BuildCanvas();
        EnsureBackdrop();
        if (_appWindow.IsVisible) ApplyFrame();
        Log.Info("overlay reloaded from config");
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
        _rectApplied = false;
        _floatingRectApplied = false;   // 呈现器切换后重新给一次初始尺寸
        Log.Info($"window mode={_config.WindowMode}");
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
        ConfigService.SaveAll(_config, _widgetStyle, _apps, _canvasFile);
        Log.Info("overlay layout persisted");
    }

    /// <summary>按配置维护窗口背景。两种「能看见窗后」的机制（同一合成管线）：
    /// - 开毛玻璃：TunableAcrylicBackdrop（直透 + 磨砂），色调/亮度来自配置，组件实心；
    /// - 关毛玻璃：TranslucentTintBackdrop（锐利直透 + 纯色），「背景色不透明度」即整窗透出率，
    ///   低不透明度直接看到窗后的桌面/游戏；不透明度=1 时为不透明实心面板（观感不变）。
    /// 曾长期采用「关 = SystemBackdrop=null + 画布不透明底色垫底」，那只能得到黑底或实心——
    /// 因为纯色 backdrop 画刷要经过 ICompositionSupportsSystemBackdrop 才由合成器逐像素混合窗外。
    /// 用参数字符串指纹跳过无变化的重挂，避免每次唤出重建。</summary>
    /// <summary>毛玻璃的固定质感参数（只留「开关 + 色调」可设，浓度不再暴露）：色调叠加浓度 0.66 兼顾
    /// 对比度与通透感；亮度层（磨砂泛白层）0.28，越低看得越清晰越透。</summary>
    private const float AcrylicTintOpacity = 0.66f;
    private const float AcrylicLuminosity = 0.28f;

    private void EnsureBackdrop()
    {
        var o = _config.Overlay;
        if (!o.Acrylic)
        {
            var tintColor = UiColor.Parse(o.Background, Math.Clamp(o.BackgroundOpacity, 0, 1));
            var tintKey = $"tint|{tintColor}";
            if (tintKey == _backdropKey) return;
            try
            {
                SystemBackdrop = null;
                SystemBackdrop = new TranslucentTintBackdrop(tintColor, _hwnd);
                _backdropKey = tintKey;
                // 画布此前按「未接通」画了不透明底色（直透未激活），这里重绘摘掉，露出窗外
                _canvas.Refresh();
                Log.Info($"backdrop applied: tint {tintColor} (acrylic off, opacity={o.BackgroundOpacity:0.###} see-through)");
            }
            catch (Exception ex)
            {
                // 个别机器/合成器不可用时兜底回实心面板：SystemBackdrop=null + 画布不透明底色
                SystemBackdrop = null;
                _backdropKey = $"solid-fallback|{tintColor}";
                Log.Error($"translucent backdrop failed, fallback to solid: {ex.Message}");
            }
            return;
        }

        var tintOpacity = AcrylicTintOpacity;
        var luminosity = AcrylicLuminosity;
        var key = "acrylic"
            + $"|{o.AcrylicTint}|{tintOpacity:0.###}|{luminosity:0.###}|{_config.Theme}";
        if (key == _backdropKey) return;

        var tint = UiColor.Parse(o.AcrylicTint, 1);
        var fallback = UiColor.Parse(o.Background, 1);

        // 先断开旧的再挂新的：Window.SystemBackdrop 同一时刻只持有一个实例
        SystemBackdrop = null;
        SystemBackdrop = new TunableAcrylicBackdrop(acrylic: true, tint, tintOpacity, luminosity, fallback, _config.Theme);
        _backdropKey = key;
        Log.Info($"backdrop applied: acrylic tint={tintOpacity:N2} lum={luminosity:N2}");
    }

    public void Show()
    {
        Log.Info($"Show() called, IsVisible={_appWindow.IsVisible}");
        try
        {
            _prevFocus = GetForegroundWindow();

            // 顺序很关键：先把窗口显示并铺满（此时无毛玻璃，立即可见），
            // 再挂 backdrop —— 否则 DWM 建合成资源的时间会全部算进唤出延迟。
            _appWindow.Show();
            // 每次唤出都重推一次（force）：alt+tab 或点过别的窗口后，Z 序会掉下来
            ApplyFrame(force: true);
            // 强制重绘：窗口尺寸未变时 SizeChanged 不触发，这里保证每次唤出
            // 都重新跑一遍带重叠纠偏的布局渲染，「打开就应看到修正后的画面」
            _canvas.Refresh();
            EnsureBackdrop();
            RaiseToTopOnce();
            Activate();
            EnsureForeground();     // Activate 抢不到前台时（如从托盘唤起）补强制取焦

            // 默认不补顶：反复置顶会和任务栏/Explorer 来回抢 Z 序，是闪烁的直接来源。
            // 确有全屏应用抢前台时再由配置打开（有界次数 + 仅在真的被顶掉时补）。
            if (_config.Behavior.ResistFullscreenApps)
                ReapplyFrame(times: 3, delayMs: 300);
            Log.Info($"Show() done, IsVisible={_appWindow.IsVisible} hwnd=0x{_hwnd:X}");
        }
        catch (Exception ex)
        {
            Log.Error("Show() exception: " + ex);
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
            Log.Info($"ensure foreground attempt {i + 1}: ok={ok} fg=0x{GetForegroundWindow():X} hwnd=0x{_hwnd:X}");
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

    /// <summary>把窗口强制铺到所在显示器，并保证 TOPMOST + 工具窗样式。
    /// 关键：整个过程必须「幂等且静止」——重复设置 WS_EX_TOPMOST 会让窗口退出再重进
    /// topmost 列表，与任务栏来回争 Z 序就是这么抖出来的（截图类遮罩只设一次，所以稳定）。</summary>
    private void ApplyFrame(bool force = false)
    {
        // 非全屏模式（无边框浮窗/常规窗口）：按持久化的窗口矩形摆放，不铺满屏幕
        if (_config.WindowMode != "fullscreen")
        {
            ApplyFloating();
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

    /// <summary>浮窗模式（无边框/常规窗口）：只设一次初始居中尺寸，之后位置尺寸完全交给 Windows
    /// 与用户拖动（不再主动 SetWindowPos 覆盖，避免把用户拖好的位置拉回）。保持 TOPMOST + 工具窗样式。</summary>
    private void ApplyFloating()
    {
        var wantEx = WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
        if (!_exApplied || _appliedEx != wantEx)
        {
            SetWindowLongPtrSafe(_hwnd, GWL_EXSTYLE, new nint(wantEx));
            SetWindowLongPtrSafe(_hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
            _appliedEx = wantEx;
            _exApplied = true;
        }

        // 只摆一次：首次唤出给个居中的初始尺寸；之后不再碰位置，用户拖到哪就是哪。
        // Z 序重推由 RaiseToTopOnce 负责，这里不参与。
        if (_floatingRectApplied) return;

        var work = GetMonitorRect(_hwnd, true);
        var w = (int)(work.Width * 0.72);
        var h = (int)(work.Height * 0.72);
        var x = work.Left + (work.Width - w) / 2;
        var y = work.Top + (work.Height - h) / 2;
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_FRAMECHANGED);
        _floatingRectApplied = true;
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
        // 右键交给 RightTapped 弹菜单，不触发关闭/拖动
        if (e.GetCurrentPoint(Root).Properties.IsRightButtonPressed) return;

        // 无边框浮窗：没有标题栏可拖，空白处按下时交给系统 caption 拖动（移动整窗）
        if (_config.WindowMode == "borderless")
        {
            if (FindParent<LauncherWidget>(e.OriginalSource as DependencyObject) != null
                || FindParent<TodoWidget>(e.OriginalSource as DependencyObject) != null
                || FindParent<FileWidget>(e.OriginalSource as DependencyObject) != null) return;
            ReleaseCapture();
            SendMessage(_hwnd, WM_NCLBUTTONDOWN, new nint(HTCAPTION), IntPtr.Zero);
            return;
        }

        if (!_config.Behavior.CloseOnBlankClick) return;

        // 命中组件内部（含按钮与框内空白）不算空白：那片区域要留给拖动/排序
        if (FindParent<LauncherWidget>(e.OriginalSource as DependencyObject) != null
            || FindParent<TodoWidget>(e.OriginalSource as DependencyObject) != null
            || FindParent<FileWidget>(e.OriginalSource as DependencyObject) != null) return;

        Hide();
        RequestClose?.Invoke();
    }

    // ==================== overlay 内右键菜单与编辑 ====================

    /// <summary>画布空白处右键：添加组件 → 分组。</summary>
    private void OnCanvasMenu(Point pos)
    {
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        var add = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem { Text = "添加组件" };
        var group = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "分组" };
        group.Click += (_, _) =>
        {
            var w = _canvas.AddWidget();
            if (!string.IsNullOrWhiteSpace(w.Title)) Log.Info($"widget added: {w.Title}");
            StatusNotified?.Invoke($"已添加分组 {w.Id}");
        };
        var todo = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "待办面板" };
        todo.Click += (_, _) =>
        {
            var w = _canvas.AddWidget("todo", cols: 5, rows: 6);
            StatusNotified?.Invoke($"已添加待办面板 {w.Id}");
        };
        var files = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "文件窗" };
        files.Click += (_, _) =>
        {
            var w = _canvas.AddWidget("file", cols: 6, rows: 4);
            StatusNotified?.Invoke($"已添加文件窗 {w.Id}（右键可添加文件 / 文件夹）");
        };
        add.Items.Add(group);
        add.Items.Add(todo);
        add.Items.Add(files);
        menu.Items.Add(add);
        menu.ShowAt(_canvas, pos);
    }

    /// <summary>打开分组专属设置弹窗（overlay 内）。</summary>
    private void OnOpenWidgetSettings(WidgetInstance widget)
    {
        var dlg = new WidgetSettingsDialog(Content.XamlRoot, _widgetStyle, _apps, widget, _hwnd, DispatcherQueue.GetForCurrentThread());
        dlg.Saved += () =>
        {
            PersistCanvas();
            Reload(_config, _widgetStyle, _apps, _canvasFile);
        };
        _ = dlg.ShowAsync();
    }

    /// <summary>添加程序：多选 exe/lnk 文件后全部加入应用库并挂到目标分组。</summary>
    private async void OnAddApp(WidgetInstance widget)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".lnk");
        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return;

        // 实测 FileOpenPicker 的完成回调不保证回到 UI 线程（会落到线程池线程）。
        // 若在回调线程直接续接（改库→写盘→Reload 碰 XAML），会抛
        // RPC_E_WRONG_THREAD(0x8001010E) 未处理异常 → 整个进程闪退，但列表/写盘已先完成，
        // 于是「重启后发现已添加成功」。必须把收尾整体封回窗口 Dispatcher 线程执行。
        DispatcherQueue.TryEnqueue(() => ApplyAddedFiles(files, widget));
    }

    /// <summary>把选中的文件加入应用库并挂到目标分组（必须在 UI 线程执行）。</summary>
    private void ApplyAddedFiles(System.Collections.Generic.IReadOnlyList<Windows.Storage.StorageFile> files, WidgetInstance widget)
    {
        foreach (var file in files)
        {
            var id = "app_" + Guid.NewGuid().ToString("N")[..6];
            var app = new AppEntry { Id = id, Name = Path.GetFileNameWithoutExtension(file.Name), Path = file.Path };
            _apps.Apps.Add(app);
            if (!widget.Apps.Contains(id)) widget.Apps.Add(id);
        }
        PersistCanvas();
        Reload(_config, _widgetStyle, _apps, _canvasFile);
        StatusNotified?.Invoke($"已添加 {files.Count} 个程序到分组「{widget.Title}」");
    }

    /// <summary>快捷方式属性编辑：启动参数、工作目录、提权等。</summary>
    private void OnEditApp(WidgetInstance widget, AppEntry app)
    {
        var dlg = new AppPropertiesDialog(Content.XamlRoot, app);
        dlg.Saved += () => { PersistCanvas(); Reload(_config, _widgetStyle, _apps, _canvasFile); };
        _ = dlg.ShowAsync();
    }

    /// <summary>状态提示由宿主（App）订阅显示。</summary>
    public event Action<string>? StatusNotified;

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
        => VisualTree.FindParent<T>(d);
}
