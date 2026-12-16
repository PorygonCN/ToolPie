using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Path = System.IO.Path;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace ToolPie.Views;

/// <summary>方格画布：计算格子度量后把组件按格数摆放到位。
/// 支持长按拖动组件换位（释放后经 PersistLayout 落盘 + 网格吸附）。</summary>
public sealed class CanvasHost : UserControl
{
    private readonly WindowConfig _cfg;
    private readonly WidgetStyleConfig _style;
    private readonly AppsConfig _apps;
    private readonly List<WidgetInstance> _widgets;
    private readonly Action? _persist;
    private readonly bool _editMode;
    /// <summary>空白命中层共享画刷（alpha=1 透明黑，肉眼不可见但保证参与命中测试）。</summary>
    private static readonly SolidColorBrush HitLayerBrush = new(Windows.UI.Color.FromArgb(1, 0, 0, 0));

    /// <summary>直透模式（关毛玻璃）的画布底色 = 纯色键品红（ARGB 255,0,255）。
    /// 与 OverlayWindow.PlainChromaKeyColorRef（COLORREF 0x00FF00FF）严格同值：
    /// 整片与色键相同的像素被 LWA_COLORKEY 检成全透明，背景锐利透出桌面；其余像素（组件）保持实心。</summary>
    private static readonly SolidColorBrush ChromaKeyBrush = new(Windows.UI.Color.FromArgb(255, 255, 0, 255));

    /// <summary>是否处于直透色键模式：仅真实 overlay（非设置预览）且未开毛玻璃时生效。
    /// 设置窗口预览是普通窗口（白底），绝不能把底色涂成色键。</summary>
    private bool PlainChromaMode => !_editMode && !_cfg.Overlay.Acrylic;

    /// <summary>编辑模式蓝色边界框共享画刷。</summary>
    private static readonly SolidColorBrush EditBoundaryBrush = new(Windows.UI.Color.FromArgb(255, 80, 150, 255));

    private readonly Action<WidgetInstance>? _widgetClicked;
    private readonly Canvas _stage = new();
    private readonly Dictionary<LauncherWidget, WidgetInstance> _byUi = new();
    private TextBlock? _versionBadge;
    private GridMetrics? _metrics;

    public GridMetrics? Metrics => _metrics;

    public event Action? CloseRequested;

    /// <summary>编辑模式（设置窗口预览）：布局/内容有改动时触发（用于标记「尚未保存」）。</summary>
    public event Action? Edited;

    /// <summary>编辑模式下的提示（拖放结果、容量警告等），由宿主转接到状态栏。</summary>
    public event Action<string>? StatusNotified;

    /// <summary>右键「打开设置」：由宿主（overlay）打开该分组的专属设置弹窗。</summary>
    public event Action<WidgetInstance>? OpenWidgetSettingsRequested;

    /// <summary>右键「添加程序」：请求宿主选择文件并添加到指定分组。</summary>
    public event Action<WidgetInstance>? AddAppRequested;

    /// <summary>右键快捷方式「设置属性」：请求宿主编辑应用属性。</summary>
    public event Action<WidgetInstance, AppEntry>? EditAppRequested;

    /// <summary>画布空白处右键：由宿主弹出「添加组件」菜单（位置为相对本控件坐标）。</summary>
    public event Action<Point>? CanvasMenuRequested;

    /// <summary>
    /// 方格画布。overlay 与设置窗口预览共用同一渲染：传入同一份 widgets 列表，
    /// 视图尺寸不同时格子等比缩放，视觉与 overlay 完全一致。
    /// </summary>
    public CanvasHost(
        WindowConfig cfg,
        WidgetStyleConfig style,
        AppsConfig apps,
        List<WidgetInstance> widgets,
        Action? persist = null,
        bool editMode = false,
        Action<WidgetInstance>? widgetClicked = null,
        double? backgroundFloor = null)
    {
        _cfg = cfg;
        _style = style;
        _apps = apps;
        _widgets = widgets;
        _persist = persist;
        _editMode = editMode;
        _widgetClicked = widgetClicked;
        _bgFloor = backgroundFloor ?? 0;

        Content = _stage;
        // 空白处右键菜单：PointPress（右键按下即弹）而非 RightTapped 组合手势。
        // 命中分组内部时由分组自己处理（内部置 Handled），这里只在空白处触发。
        PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(this);
            if (!p.Properties.IsRightButtonPressed) return;
            // 命中分组内部时交给分组自己处理（添加程序/设置/删除）
            if (VisualTree.FindParent<LauncherWidget>(e.OriginalSource as DependencyObject) != null) return;
            Log.Info($"canvas blank right-click at ({p.Position.X:0.},{p.Position.Y:0.}) source={e.OriginalSource}");
            CanvasMenuRequested?.Invoke(p.Position);
            e.Handled = true;
        };
        // 面板底色：盖在毛玻璃之上，颜色与浓度都来自配置（0 = 只剩毛玻璃）
        Background = BuildBackground();
        SizeChanged += (_, _) => Render();
        Loaded += (_, _) => Render();

        if (_editMode)
        {
            // 编辑模式（仅预览）：黄色边框标记 CanvasHost 本体，帮认层级；真实 overlay 不加
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 224, 224, 68));
            BorderThickness = new Thickness(2);
            // 允许把 exe/快捷方式拖到某个分组上
            AllowDrop = true;
            DragOver += OnDragOver;
            Drop += OnDrop;
        }
    }
    private readonly double _bgFloor;
    private bool _interactionLocked;

    /// <summary>预览平移（Ctrl 按住）期间锁死分组的指针交互（长按拖动/点击/排序让位给视口平移）。</summary>
    public void SetInteractionLocked(bool locked)
    {
        _interactionLocked = locked;
        foreach (var wig in _stage.Children.OfType<LauncherWidget>())
            wig.IsHitTestVisible = !locked;
    }

    /// <summary>强制重绘一次。overlay 是常驻单例窗口：Hide 再 Show 时尺寸不变、
    /// SizeChanged 不会触发，宿主需在每次唤出时主动调用，保证画面始终是修正后的最新布局。</summary>
    public void Refresh() => Render();

    public void Render()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        // 面板底色随主题/配置实时刷新（构造只设过一次，主题切换后必须重绘）
        Background = BuildBackground();

        var m = GridMetrics.Compute(
            ActualWidth, ActualHeight,
            _cfg.Canvas.Columns, _cfg.Canvas.CellMinSize, _cfg.Canvas.PaddingMode,
            Math.Max(0, _style.Layout.BoxMargin));

        _metrics = m;
        Log.Info($"canvas metrics: avail={ActualWidth:0.}x{ActualHeight:0.} columns={m.Columns} rows={m.Rows} cell={m.CellSize:0.} pad=({m.PadLeft:0.},{m.PadTop:0.})");

        // 绘制前兜底：把任何重叠/越界修正到空位，保证画布上不存在持久重叠。
        // 覆盖旧配置脏数据与任何遗漏路径；有改动才落盘，避免固定布局反复写。
        if (FixOverlaps()) SaveLayout();

        _stage.Children.Clear();
        _byUi.Clear();

        // 空白点击垫底层：铺满画布的透明矩形（Fill 非 null 才参与命中测试）。
        // 底色为 0/纯毛玻璃时 CanvasHost 自身背景完全透明，空白处整棵 visual 树
        // 无命中对象，右键按下连路由事件都产生不了——之前挂 RightTapped / PointerPressed
        // 都收不到就是这个原因。分组画在本层之上，其内部命中不受影响、仍由分组自己处理。
        // 直透色键模式下画布底色 = 纯色键（实心不透明）已能承担命中测试，再叠命中矩形会把
        // 每一像素都混出「不等于色键」的颜色、整窗抠不透明，因此必须跳过。
        if (!PlainChromaMode)
            _stage.Children.Add(new Rectangle
            {
                Width = ActualWidth,
                Height = ActualHeight,
                Fill = HitLayerBrush,
            });

        if (_editMode)
        {
            // 仅预览：蓝色细框标记 Canvas（_stage）边界，认层级用；真实 overlay 不加
            _stage.Children.Add(new Rectangle
            {
                Width = ActualWidth,
                Height = ActualHeight,
                Stroke = EditBoundaryBrush,
                StrokeThickness = 3,
                IsHitTestVisible = false,
            });
        }

        if (_cfg.Overlay.ShowGridLines && !PlainChromaMode) DrawGridLines(m);

        foreach (var w in _widgets)
        {
            if (!m.Fits(w.Col, w.Row, w.ColSpan, w.RowSpan))
            {
                Log.Error($"widget '{w.Id}' out of grid: col={w.Col} row={w.Row} span={w.ColSpan}x{w.RowSpan}, grid={m.Columns}x{m.Rows}");
                continue;
            }

            var apps = ResolveApps(w);
            // 直透色键模式下卡片底色必须完全不透明：半透明卡片会与色键混出「不等于色键」的颜色，
            // 呈现为不透明的紫色卡；打成纯色才能让卡实心且不被色键污染。
            var widget = new LauncherWidget(w, apps, m.CellSize, _cfg, _style,
                () => CloseRequested?.Invoke(),
                _editMode ? () => _widgetClicked?.Invoke(w) : null,
                // 注意参数顺序：chromaOpaque 在可省略形参之后，必须用命名实参
                chromaOpaque: PlainChromaMode);

            // 长按拖动：实时吸附网格移动，释放后落盘
            widget.MoveDrag += OnMoveDrag;
            widget.MoveEnd += OnMoveEnd;
            widget.AppsReordered += SaveLayout;
            widget.WidgetMenuRequested += OnWidgetMenu;
            widget.AppMenuRequested += OnAppMenu;
            widget.HeaderSettingsClicked += wig => OpenWidgetSettingsRequested?.Invoke(w);
            widget.ResizeDrag += OnResizeDrag;
            widget.ResizeEnd += OnResizeEnd;
            _byUi[widget] = w;

            // 间距已含在网格几何里：框左缘与格线重合，相邻框间距恒等于 BoxMargin，天然对齐
            Canvas.SetLeft(widget, m.Left(w.Col));
            Canvas.SetTop(widget, m.Top(w.Row));
            widget.Width = Math.Max(1, m.Width(w.ColSpan));
            widget.Height = Math.Max(1, m.Height(w.RowSpan));
            _stage.Children.Add(widget);

            // 卡片层级感：让分组浮起投下柔和阴影（ThemeShadow 以画布表面作接收者）。
            // 编辑模式（设置窗口预览）不加：预览区要的是扁平的格子参照系。
            if (!_editMode && _style.Frame.Shadow)
            {
                try
                {
                    var ts = new ThemeShadow();
                    ts.Receivers.Add(this);              // 画布背景即投影落面
                    widget.Translation = new Vector3(0, 0, 24);   // 抬高 24px 激活离焦阴影
                    widget.Shadow = ts;
                }
                catch (Exception ex) { Log.Error("widget shadow failed: " + ex.Message); }
            }

            Log.Info($"placed widget '{w.Id}' {w.ColSpan}x{w.RowSpan} at ({m.Left(w.Col):0.},{m.Top(w.Row):0.}) size={widget.Width:0.}x{widget.Height:0.} apps={apps.Count}");
        }

        // 右下角版本号角标：作为比对「是否最新发布」的依据，可配置开关
        if (_cfg.Overlay.ShowVersion)
        {
            _versionBadge ??= new TextBlock
            {
                IsHitTestVisible = false,
                FontSize = 12,
                Opacity = 0.6,
                Text = $"v{AppInfo.Version}",
            };
            // Canvas 只有 Left/Top；先自测量再按右下角定位
            _versionBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var bw = Math.Max(_versionBadge.DesiredSize.Width, _versionBadge.Text.Length * 7.0);
            var bh = Math.Max(_versionBadge.DesiredSize.Height, 16.0);
            Canvas.SetLeft(_versionBadge, ActualWidth - bw - 14);
            Canvas.SetTop(_versionBadge, ActualHeight - bh - 10);
            _stage.Children.Add(_versionBadge);
        }

        // 重建后恢复平移锁定状态（Ctrl 拖动期间不响应分组交互）
        if (_interactionLocked) SetInteractionLocked(true);
    }

    // ==================== 长按拖拽组件移动 ====================

    private LauncherWidget? _dragging;
    private Windows.Foundation.Point _dragOffset;   // 按下时指针相对组件左上角的偏移
    private bool _haveDragOffset;

    /// <summary>拖动中：自由跟随指针（组件左上角 = 指针位置 − 按下时偏移），不做网格吸附。
    /// 用「上帧逻辑坐标 + 本帧偏移变化量」的纯增量更新：
    /// 不调 TransformToVisual（它会强制同步布局，指针事件被布局 pass 排队拖住 → 组件跟手慢）。</summary>
    private void OnMoveDrag(LauncherWidget wig, Windows.Foundation.Point local)
    {
        if (_metrics == null || !_byUi.ContainsKey(wig)) return;

        // 第一次采样即按下时的相对偏移：此前组件未移动，local 恰好等于偏移量
        if (!_haveDragOffset || !ReferenceEquals(_dragging, wig))
        {
            _dragging = wig;
            _haveDragOffset = true;
            _dragOffset = local;
        }

        Canvas.SetLeft(wig, Canvas.GetLeft(wig) + local.X - _dragOffset.X);
        Canvas.SetTop(wig, Canvas.GetTop(wig) + local.Y - _dragOffset.Y);
    }

    /// <summary>松手：把自由位置吸附到最近格（越界/与他人重叠则就近找空格），写回配置并落盘。</summary>
    private void OnMoveEnd(LauncherWidget wig)
    {
        _haveDragOffset = false;
        _dragging = null;

        var m = _metrics;
        if (m == null || !_byUi.TryGetValue(wig, out var w)) return;

        var step = m.CellSize + m.CellGap;
        var col = (int)Math.Round((Canvas.GetLeft(wig) - m.PadLeft) / step);
        var row = (int)Math.Round((Canvas.GetTop(wig) - m.PadTop) / step);

        if (!m.Fits(col, row, w.ColSpan, w.RowSpan)
            || _widgets.Any(o => !ReferenceEquals(o, w) && Overlaps(col, row, w.ColSpan, w.RowSpan, o)))
        {
            var fallback = FindFreeSlot(col, row, w.ColSpan, w.RowSpan, w);
            if (fallback == null) return;   // 整个画布都放不下：保持原样
            (col, row) = fallback.Value;
        }

        w.Col = col;
        w.Row = row;
        Canvas.SetLeft(wig, m.Left(col));
        Canvas.SetTop(wig, m.Top(row));
        SaveLayout();
    }

    private void SaveLayout()
    {
        _persist?.Invoke();
        if (_editMode) Edited?.Invoke();
    }

    // ==================== overlay 内右键菜单 ====================

    /// <summary>分组右键：添加程序 / 打开设置 / 删除分组。</summary>
    private void OnWidgetMenu(LauncherWidget wig, Point pos)
    {
        if (!_byUi.TryGetValue(wig, out var w)) return;
        var menu = new MenuFlyout();

        var addApp = new MenuFlyoutItem { Text = "添加程序" };
        addApp.Click += (_, _) => AddAppRequested?.Invoke(w);
        menu.Items.Add(addApp);

        var settings = new MenuFlyoutItem { Text = "打开设置" };
        settings.Click += (_, _) => OpenWidgetSettingsRequested?.Invoke(w);
        menu.Items.Add(settings);

        menu.Items.Add(new MenuFlyoutSeparator());

        var delete = new MenuFlyoutItem { Text = "删除分组", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 53, 69)) };
        delete.Click += (_, _) => { RemoveWidget(w); };
        menu.Items.Add(delete);

        menu.ShowAt(wig, pos);
    }

    /// <summary>快捷方式右键：设置属性 / 删除（红色）。</summary>
    private void OnAppMenu(LauncherWidget wig, AppEntry app, Point pos)
    {
        if (!_byUi.TryGetValue(wig, out var w)) return;
        var menu = new MenuFlyout();

        var props = new MenuFlyoutItem { Text = "设置属性…" };
        props.Click += (_, _) => EditAppRequested?.Invoke(w, app);
        menu.Items.Add(props);

        menu.Items.Add(new MenuFlyoutSeparator());

        var delete = new MenuFlyoutItem { Text = "删除", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 53, 69)) };
        delete.Click += (_, _) =>
        {
            w.Apps.Remove(app.Id);
            SaveLayout();
            Render();
        };
        menu.Items.Add(delete);

        menu.ShowAt(wig, pos);
    }

    // ==================== 右下角拖拽调尺寸 ====================

    private void OnResizeDrag(LauncherWidget wig, double width, double height)
    {
        if (!_byUi.TryGetValue(wig, out var w) || _metrics == null) return;
        var m = _metrics;
        var step = m.CellSize + m.CellGap;
        var cols = Math.Clamp((int)Math.Round((width - m.CellGap) / step), 1, m.Columns - w.Col);
        var rows = Math.Clamp((int)Math.Round((height - m.CellGap) / step), 1, m.Rows - w.Row);
        // 实时预览：直接改 UI 尺寸（不落盘）
        wig.Width = Math.Max(1, m.Width(cols));
        wig.Height = Math.Max(1, m.Height(rows));
    }

    private void OnResizeEnd(LauncherWidget wig)
    {
        if (!_byUi.TryGetValue(wig, out var w) || _metrics == null) return;
        var m = _metrics;
        var step = m.CellSize + m.CellGap;
        var wantCols = Math.Clamp((int)Math.Round((wig.Width - m.CellGap) / step), 1, m.Columns - w.Col);
        var wantRows = Math.Clamp((int)Math.Round((wig.Height - m.CellGap) / step), 1, m.Rows - w.Row);

        if (wantCols == w.ColSpan && wantRows == w.RowSpan) return;   // 尺寸没变，无需处理

        // 1) 当前位置放得下期望尺寸 → 直接采用（缩小天然满足）
        if (!_widgets.Any(o => !ReferenceEquals(o, w) && Overlaps(w.Col, w.Row, wantCols, wantRows, o)))
        {
            w.ColSpan = wantCols;
            w.RowSpan = wantRows;
        }
        else
        {
            // 2) 被其他分组挡住：尝试把整个框挪到附近空位，保持用户想要的尺寸
            var slot = FindFreeSlot(w.Col, w.Row, wantCols, wantRows, w);
            if (slot != null)
            {
                w.Col = slot.Value.col;
                w.Row = slot.Value.row;
                w.ColSpan = wantCols;
                w.RowSpan = wantRows;
                StatusNotified?.Invoke($"空间被其他分组占用，已把「{w.Id}」自动挪到 ({w.Col},{w.Row}) 格");
            }
            else
            {
                // 3) 整个画布都放不下 → 恢复原尺寸并提示，不落盘
                StatusNotified?.Invoke($"空间不足：{wantCols}×{wantRows} 格在画布上放不下，已恢复原大小");
                wig.Width = Math.Max(1, m.Width(w.ColSpan));
                wig.Height = Math.Max(1, m.Height(w.RowSpan));
                return;
            }
        }

        Canvas.SetLeft(wig, m.Left(w.Col));
        Canvas.SetTop(wig, m.Top(w.Row));
        wig.Width = Math.Max(1, m.Width(w.ColSpan));
        wig.Height = Math.Max(1, m.Height(w.RowSpan));
        SaveLayout();
        Render();
    }

    private static bool Overlaps(int col, int row, int spanX, int spanY, WidgetInstance other)
        => col < other.Col + other.ColSpan
           && col + spanX > other.Col
           && row < other.Row + other.RowSpan
           && row + spanY > other.Row;

    /// <summary>从目标格开始按距离螺旋向外，找第一个空着且放得下的格子。</summary>
    private (int col, int row)? FindFreeSlot(int col, int row, int spanX, int spanY, WidgetInstance self)
    {
        var m = _metrics;
        if (m == null) return null;

        for (var radius = 0; radius <= Math.Max(m.Columns, m.Rows); radius++)
        {
            for (var dc = -radius; dc <= radius; dc++)
            {
                for (var dr = -radius; dr <= radius; dr++)
                {
                    // 只扫当前半径的边，避免重复
                    if (Math.Max(Math.Abs(dc), Math.Abs(dr)) != radius) continue;

                    var c = col + dc;
                    var r = row + dr;
                    if (!m.Fits(c, r, spanX, spanY)) continue;
                    if (_widgets.Any(o => !ReferenceEquals(o, self) && Overlaps(c, r, spanX, spanY, o))) continue;
                    return (c, r);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// 绘制前兜底：把任何重叠/越界的分组修正到附近空位（序号靠后者让位），
    /// 保证画布上不存在持久重叠。返回是否有改动（有改动时由调用方落盘）。
    /// 整个画布确实放不下时保持原样，由布局校验在保存时给出明确报错。
    /// </summary>
    private bool FixOverlaps()
    {
        var m = _metrics;
        if (m == null) return false;

        var changed = false;
        for (var i = 0; i < _widgets.Count; i++)
        {
            var w = _widgets[i];
            var spanX = Math.Min(Math.Max(1, w.ColSpan), Math.Max(1, m.Columns));
            var spanY = Math.Min(Math.Max(1, w.RowSpan), Math.Max(1, m.Rows));
            var col = w.Col;
            var row = w.Row;

            // 越界：先尝试就近拉回，失败则退到左上角
            if (!m.Fits(col, row, spanX, spanY))
            {
                var restore = FindFreeSlot(col, row, spanX, spanY, w);
                col = restore?.col ?? 0;
                row = restore?.row ?? 0;
                changed = true;
            }

            // 与序号更早的框重叠：后者让位，挪到最近空位
            for (var j = 0; j < i; j++)
            {
                var o = _widgets[j];
                if (ReferenceEquals(o, w) || !Overlaps(col, row, spanX, spanY, o)) continue;
                var slot = FindFreeSlot(col, row, spanX, spanY, w);
                if (slot != null)
                {
                    col = slot.Value.col;
                    row = slot.Value.row;
                }
                changed = true;
                break;
            }

            if (col != w.Col || row != w.Row)
            {
                w.Col = col;
                w.Row = row;
            }
        }

        if (changed)
            StatusNotified?.Invoke("检测到分组重叠/越界，已自动调整布局到空位");
        return changed;
    }

    private List<AppEntry> ResolveApps(WidgetInstance w)
        => w.Apps
            .Select(id => _apps.Apps.FirstOrDefault(a => a.Id == id))
            .Where(a => a != null)
            .Cast<AppEntry>()
            .ToList();

    /// <summary>底色画刷：开晕影时用径向渐变（中心透、四周渐深），否则平色。
    /// 浅色主题用浅色预设底（深色配置色在浅色下无意义），并抬高不透明度保证可辨。</summary>
    private Brush BuildBackground()
    {
        // 直透色键模式：空白处必须涂成「纯色键」（不透明、无渐变），LWA_COLORKEY 才能整片抠透明。
        // 任何半透明/渐变叠加都会让像素不再等于色键，从而整窗变实心。
        if (PlainChromaMode) return ChromaKeyBrush;

        var o = _cfg.Overlay;
        var light = UiColor.IsLight(_cfg.Theme);
        // 编辑模式（设置窗口预览）下强制底色不透明度至少一个下限，浅色背景下也能看清格子
        var opacity = light
            ? Math.Max(0.55, Math.Max(o.BackgroundOpacity, _bgFloor))
            : Math.Max(o.BackgroundOpacity, _bgFloor);
        var inner = UiColor.Parse(light ? "#F3F4F6" : o.Background, opacity);

        if (!o.Vignette || o.VignetteStrength <= 0)
            return new SolidColorBrush(inner);

        var edge = UiColor.Parse(o.Background, Math.Min(1, opacity + o.VignetteStrength));

        var brush = new RadialGradientBrush
        {
            Center = new Windows.Foundation.Point(0.5, 0.5),
            GradientOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RadiusX = 0.75,
            RadiusY = 0.75,
        };

        // GradientStops 是只读集合，只能往里加
        brush.GradientStops.Add(new GradientStop { Color = inner, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = inner, Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = edge, Offset = 1 });

        return brush;
    }

    private void DrawGridLines(GridMetrics m)
    {
        // 浅色主题下网格线用深色（默认白线在浅底上看不见），并抬高到可辨的不透明度
        var light = UiColor.IsLight(_cfg.Theme);
        var lineColor = light ? "#1A1F26" : _cfg.Overlay.GridLineColor;
        var lineOpacity = light ? Math.Max(_cfg.Overlay.GridLineOpacity, 0.14) : _cfg.Overlay.GridLineOpacity;
        var lineBrush = UiColor.Brush(lineColor, lineOpacity);
        var count = Math.Max(1, m.Columns);
        for (var i = 0; i <= count; i++)
        {
            var line = new Line
            {
                X1 = m.Left(i),                 Y1 = m.Top(0), X2 = m.Left(i), Y2 = m.Top(m.Rows),
                Stroke = lineBrush,
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }

        for (var j = 0; j <= m.Rows; j++)
        {
            var line = new Line
            {
                X1 = m.Left(0), Y1 = m.Top(j), X2 = m.Left(m.Columns), Y2 = m.Top(j),
                Stroke = lineBrush,
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }
    }

    // ==================== 编辑模式：新建分组 ====================

    /// <summary>新建分组并铺到第一个空位（画布满时放到原点，渲染层会吸附）。
    /// 默认 6×6 格：当前组件规格下约能放 9 个应用，避免新框很快被塞满。</summary>
    public WidgetInstance AddWidget(int cols = 6, int rows = 6)
    {
        var id = "w" + Guid.NewGuid().ToString("N")[..6];
        var candidate = new WidgetInstance
        {
            Id = id,
            Title = "分组",
            Col = 0,
            Row = 0,
            ColSpan = Math.Max(1, cols),
            RowSpan = Math.Max(1, rows),
            Apps = new List<string>(),
        };

        var m = _metrics;
        if (m != null)
        {
            var slot = FindFreeSlot(0, 0, candidate.ColSpan, candidate.RowSpan, candidate);
            if (slot != null)
            {
                candidate.Col = slot.Value.col;
                candidate.Row = slot.Value.row;
            }
        }

        _widgets.Add(candidate);
        Render();
        SaveLayout();   // overlay 内新建时立即落盘（编辑模式额外触发 Edited）
        return candidate;
    }

    /// <summary>移除某个分组（编辑模式：设置窗口删除）。</summary>
    public bool RemoveWidget(WidgetInstance w)
    {
        var removed = _widgets.Remove(w);
        if (removed)
        {
            Render();
            SaveLayout();
        }
        return removed;
    }

    // ==================== 编辑模式：拖入 exe / 快捷方式到分组 ====================

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var target = HitWidget(e.GetPosition(this));
        if (e.DragUIOverride != null) e.DragUIOverride.Caption = target != null ? "放入此分组" : "拖到某个分组上";
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            e.Handled = true;

            var items = await e.DataView.GetStorageItemsAsync();
            if (items == null || items.Count == 0) return;

            var target = HitWidget(e.GetPosition(this));
            if (target == null || !_byUi.TryGetValue(target, out var widget))
            {
                StatusNotified?.Invoke("请把 exe / 快捷方式拖到某个分组上");
                return;
            }

            var capacity = LayoutValidator.Capacity(widget, _style);
            var added = false;
            foreach (var item in items)
            {
                if (item is not Windows.Storage.StorageFile f) continue;
                if (widget.Apps.Count >= capacity)
                {
                    StatusNotified?.Invoke($"分组已放满 {capacity} 个应用，多出的不会显示——请把框做大或先移除一些应用");
                    break;
                }
                if (AddDroppedFile(widget, f.Path)) added = true;
            }

            if (added)
            {
                Render();
                Edited?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Log.Error("canvas drop failed: " + ex);
        }
    }

    private bool AddDroppedFile(WidgetInstance w, string path)
    {
        var ext = Path.GetExtension(path);
        if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var full = Path.GetFullPath(path);
            var existing = _apps.Apps.FirstOrDefault(a => string.Equals(a.Path, full, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (!w.Apps.Contains(existing.Id))
                {
                    w.Apps.Add(existing.Id);
                    return true;
                }
                return false;
            }

            var app = new AppEntry
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Name = Path.GetFileNameWithoutExtension(full),
                Path = full,
            };
            _apps.Apps.Add(app);
            w.Apps.Add(app.Id);
            Log.Info($"dropped app added: {app.Name} ({app.Path})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("add dropped file failed: " + ex.Message);
            return false;
        }
    }

    /// <summary>按画布坐标命中最上层分组。</summary>
    private LauncherWidget? HitWidget(Windows.Foundation.Point p)
    {
        foreach (var wig in _stage.Children.OfType<LauncherWidget>())
        {
            var pos = wig.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (p.X >= pos.X && p.X <= pos.X + wig.ActualWidth
                && p.Y >= pos.Y && p.Y <= pos.Y + wig.ActualHeight)
                return wig;
        }
        return null;
    }
}
