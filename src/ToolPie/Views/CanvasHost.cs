using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Path = System.IO.Path;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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

    /// <summary>编辑模式蓝色边界框共享画刷。</summary>
    private static readonly SolidColorBrush EditBoundaryBrush = new(Windows.UI.Color.FromArgb(255, 80, 150, 255));

    private readonly Action<WidgetInstance>? _widgetClicked;
    private readonly Canvas _stage = new();
    private readonly Dictionary<IWidgetView, WidgetInstance> _byUi = new();
    /// <summary>布局有真实改动时才需要重渲染（首帧 + 编辑操作直接调 Render;由宿主在
    /// 每次唤出时调用 Refresh 校验）。拖拽/排序/换位等交互都是就地修改视觉树，
    /// 无需重渲染——全量重建正是每次唤出卡顿的来源。</summary>
    private bool _dirty = true;
    private double _lastW, _lastH;   // 上次渲染时的画布尺寸（唤出时兜底比对）
    private TextBlock? _versionBadge;
    private GridMetrics? _metrics;
    /// <summary>背景图路径缓存：路径/不透明度变化才重建画刷，避免每次 Render 重新解码磁盘图。</summary>
    private string _lastBgImage = "\0";
    private ImageBrush? _bgImageBrush;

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

        // 冷启动预热：后台把本次会话涉及的应用图标先提取/写盘（幂等），
        // 首次唤出面板时 CreateCell 走盘上快速路径，不在 UI 线程同步提取
        IconService.Prewarm(_apps.Apps.Select(a => a.Path));

        Content = _stage;
        // 空白处右键菜单：PointPress（右键按下即弹）而非 RightTapped 组合手势。
        // 命中分组内部时由分组自己处理（内部置 Handled），这里只在空白处触发。
        PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(this);
            if (!p.Properties.IsRightButtonPressed) return;
            // 命中组件内部时交给组件自己处理（右键菜单/添加程序/设置/删除）
            var srcEl = e.OriginalSource as DependencyObject;
            if (VisualTree.FindParent<LauncherWidget>(srcEl) != null
                || VisualTree.FindParent<TodoWidget>(srcEl) != null) return;
            Log.Info($"canvas blank right-click at ({p.Position.X:0.},{p.Position.Y:0.}) source={e.OriginalSource}");
            CanvasMenuRequested?.Invoke(p.Position);
            e.Handled = true;
        };
        // 面板底色：盖在毛玻璃之上，颜色与浓度都来自配置（0 = 只剩毛玻璃）；
        // 透明直透模式（overlay + 毛玻璃关）底色交给窗口背板 backdrop，这里不设
        Background = BuildBackground(!_editMode && !_cfg.Overlay.Acrylic && TranslucentState.Active);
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
        foreach (var wig in _stage.Children.OfType<IWidgetView>())
            if (wig is FrameworkElement fe) fe.IsHitTestVisible = !locked;
    }

    /// <summary>宿主在每次唤出 overlay 时调用：仅当布局有改动或画布尺寸变化才重渲染一次；
    /// 否则沿用现有视觉树（窗口隐藏期间视觉树一直保留，尺寸未变无需重排）。</summary>
    public void Refresh()
    {
        if (!_dirty
            && Math.Abs(ActualWidth - _lastW) < 0.5
            && Math.Abs(ActualHeight - _lastH) < 0.5) return;
        Render();
    }

    public void Render()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        _dirty = false;              // 树已是最新：后续唤出无需再重渲染
        _lastW = ActualWidth;
        _lastH = ActualHeight;

        // 面板底色随主题/配置实时刷新（构造只设过一次，主题切换后必须重绘）
        // 透明直透模式（overlay + 毛玻璃关）：底色由 TranslucentTintBackdrop 挂在窗口背板层，
        // 画布绝不能再画不透明纯色矩形——一画就把窗外钉死了。此模式只画边缘晕影（中心全透、四面渐深）。
        // 其余情况（毛玻璃开 / 设置窗预览 / 直透 backdrop 没接上）画布铺背景色，与改版前观感一致。
        var translucent = !_editMode && !_cfg.Overlay.Acrylic && TranslucentState.Active;
        var bgBrush = BuildBackground(translucent);
        Background = bgBrush;   // 兼容：个别控件模板会画 Background；真实渲染以显式矩形/backdrop 为准

        // 渲染诊断：记录实际画到底层的画刷，排查「黑色面板」类问题用
        var painted = Background switch
        {
            SolidColorBrush s => s.Color.ToString(),
            RadialGradientBrush r when r.GradientStops.Count > 0 => r.GradientStops[0].Color.ToString(),
            null => "backdrop (see-through)",
            _ => "unknown",
        };
        Log.Info($"canvas bg painted: theme={_cfg.Theme} acrylic={_cfg.Overlay.Acrylic} color={_cfg.Overlay.Background} opacity={_cfg.Overlay.BackgroundOpacity} brush={painted}");

        // 网格以「格子边长」为锚点：配置里可设的是 cellSize（格子边长），列数/行数由程序按画布
        // 尺寸反推（FHD≈12 列、4K≈24 列，格子视觉大小一致）；算出的实际列数回写进配置文件
        //（window.canvas.columns）作为记录值，手工改 columns 只会在下次渲染被复核覆盖。
        var cellGap = Math.Max(0, _style.Layout.BoxMargin);
        var m = GridMetrics.ComputeFromCellSize(
            ActualWidth, ActualHeight,
            _cfg.Canvas.CellSize, _cfg.Canvas.PaddingMode, cellGap);

        // 只有计算值变化才落盘，避免每次唤出反复写配置；配置写盘自带 SuppressNext 防 watcher 重载回环
        if (!_editMode && _persist != null && m.Columns != _cfg.Canvas.Columns)
        {
            _cfg.Canvas.Columns = m.Columns;
            _persist();
            Log.Info($"canvas columns derived from cellSize={_cfg.Canvas.CellSize} => {m.Columns} (persisted to config)");
        }

        _metrics = m;
        Log.Info($"canvas metrics: avail={ActualWidth:0.}x{ActualHeight:0.} columns={m.Columns} rows={m.Rows} cell={m.CellSize:0.} pad=({m.PadLeft:0.},{m.PadTop:0.})");

        // 绘制前兜底：把任何重叠/越界修正到空位，保证画布上不存在持久重叠。
        // 覆盖旧配置脏数据与任何遗漏路径；有改动才落盘，避免固定布局反复写。
        if (FixOverlaps()) SaveLayout();

        _stage.Children.Clear();
        _byUi.Clear();

        // 底色层：WinUI3 UserControl 默认模板不渲染 Control.Background（只画内容），
        // 历史上「毛玻璃关 = 纯黑底」就是它根本没上屏。用铺满画布的矩形保证底色一定画出；
        // 透明直透模式（translucent）底色在窗口背板层（TranslucentTintBackdrop），这里不画。
        if (bgBrush != null)
        {
            _stage.Children.Add(new Rectangle
            {
                Width = ActualWidth,
                Height = ActualHeight,
                Fill = bgBrush,
                IsHitTestVisible = false,
            });
        }

        // 空白点击垫底层：铺满画布的透明矩形（Fill 非 null 才参与命中测试）。
        // 底色为 0/纯毛玻璃时 CanvasHost 自身背景完全透明，空白处整棵 visual 树
        // 无命中对象，右键按下连路由事件都产生不了——之前挂 RightTapped / PointerPressed
        // 都收不到就是这个原因。分组画在本层之上，其内部命中不受影响、仍由分组自己处理。
        _stage.Children.Add(new Rectangle
        {
            Width = ActualWidth,
            Height = ActualHeight,
            Fill = HitLayerBrush,
        });

        // 背景图层（可空）：盖在底色之上、网格线之下，按配置不透明度显示
        if (UpdateBackgroundImage())
        {
            var bgRect = new Rectangle
            {
                Width = ActualWidth,
                Height = ActualHeight,
                Fill = _bgImageBrush,
                IsHitTestVisible = false,
            };
            // 不透明度双保险：画刷级 + 元素级都按配置给（Brush.Opacity 在个别合成路径可能不生效）
            bgRect.Opacity = Math.Clamp(_cfg.Overlay.BackgroundImageOpacity, 0, 1);
            _stage.Children.Add(bgRect);
        }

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

        if (_cfg.Overlay.ShowGridLines) DrawGridLines(m);

        foreach (var w in _widgets)
        {
            // 网格随屏幕自适应（自动列数）：span 超出当前网格时仅渲染期局部压回，
            // 绝不写回配置文件（避免任意小窗口/副屏渲染把用户的 span 永久改小落盘）。
            var spanX = Math.Min(Math.Max(1, w.ColSpan), Math.Max(1, m.Columns));
            var spanY = Math.Min(Math.Max(1, w.RowSpan), Math.Max(1, m.Rows));
            if (!m.Fits(w.Col, w.Row, spanX, spanY))
            {
                Log.Error($"widget '{w.Id}' out of grid: col={w.Col} row={w.Row} span={w.ColSpan}x{w.RowSpan}, grid={m.Columns}x{m.Rows}");
                continue;
            }

            // 每个组件按实例覆盖解析生效样式（无覆盖 = 全局默认）；未覆盖项跟随全局默认改动
            var eff = _style.ForWidget(w);

            IWidgetView widget;
            if (w.Type == "todo")
            {
                // 待办面板：内容层是待办列表，不挂应用
                var todo = new TodoWidget(w, _cfg, eff);
                todo.MoveDrag += OnMoveDrag;
                todo.MoveEnd += OnMoveEnd;
                todo.WidgetMenuRequested += OnWidgetMenu;
                todo.ResizeDrag += OnResizeDrag;
                todo.ResizeEnd += OnResizeEnd;
                todo.Changed += SaveLayout;   // 待办新增/勾选即落盘
                widget = todo;
            }
            else if (w.Type == "file")
            {
                // 文件窗：文件/文件夹瓷片，点按打开。编辑走设置弹窗（宿主 OpenWidgetSettingsRequested）
                var file = new FileWidget(w, _cfg, eff,
                    () => CloseRequested?.Invoke(),
                    _editMode ? () => _widgetClicked?.Invoke(w) : null);
                file.MoveDrag += OnMoveDrag;
                file.MoveEnd += OnMoveEnd;
                file.WidgetMenuRequested += OnWidgetMenu;
                file.HeaderSettingsClicked += _ => OpenWidgetSettingsRequested?.Invoke(w);
                file.FileItemMenuRequested += OnFileMenu;
                file.ResizeDrag += OnResizeDrag;
                file.ResizeEnd += OnResizeEnd;
                widget = file;
            }
            else
            {
                var apps = ResolveApps(w);
                var launcher = new LauncherWidget(w, apps, m.CellSize, _cfg, eff,
                    () => CloseRequested?.Invoke(),
                    _editMode ? () => _widgetClicked?.Invoke(w) : null);

                // 长按拖动：实时吸附网格移动，释放后落盘
                launcher.MoveDrag += OnMoveDrag;
                launcher.MoveEnd += OnMoveEnd;
                launcher.AppsReordered += SaveLayout;
                launcher.CrossDragMoved += OnCrossDragMoved;
                launcher.CrossDragEnded += OnCrossDragEnded;
                launcher.CrossDragCancelled += OnCrossDragCancelled;
                launcher.WidgetMenuRequested += OnWidgetMenu;
                launcher.AppMenuRequested += OnAppMenu;
                launcher.HeaderSettingsClicked += _ => OpenWidgetSettingsRequested?.Invoke(w);
                launcher.ResizeDrag += OnResizeDrag;
                launcher.ResizeEnd += OnResizeEnd;
                widget = launcher;
            }

            var el = (FrameworkElement)widget;
            _byUi[widget] = w;

            // 间距已含在网格几何里：框左缘与格线重合，相邻框间距恒等于 BoxMargin，天然对齐
            Canvas.SetLeft(el, m.Left(w.Col));
            Canvas.SetTop(el, m.Top(w.Row));
            el.Width = Math.Max(1, m.Width(spanX));
            el.Height = Math.Max(1, m.Height(spanY));
            _stage.Children.Add(el);

            // 卡片层级感：让组件浮起投下柔和阴影（ThemeShadow 以画布表面作接收者）。
            // 编辑模式（设置窗口预览）不加：预览区要的是扁平的格子参照系。
            if (!_editMode && eff.Frame.Shadow)
            {
                try
                {
                    var ts = new ThemeShadow();
                    ts.Receivers.Add(this);              // 画布背景即投影落面
                    el.Translation = new Vector3(0, 0, 24);   // 抬高 24px 激活离焦阴影
                    el.Shadow = ts;
                }
                catch (Exception ex) { Log.Error("widget shadow failed: " + ex.Message); }
            }

            Log.Info($"placed widget '{w.Id}' type={w.Type} {w.ColSpan}x{w.RowSpan} at ({m.Left(w.Col):0.},{m.Top(w.Row):0.}) size={el.Width:0.}x{el.Height:0.}");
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

    private IWidgetView? _dragging;
    private Windows.Foundation.Point _dragOffset;   // 按下时指针相对组件左上角的偏移
    private bool _haveDragOffset;

    // ---- 跨分组拖动：全局幽灵 + 目标分组高亮（排序指针飞出源分组边界时接手）----
    private LauncherWidget? _crossSource;   // 当前跨组拖动的源分组（幽灵外观来源）
    private Grid? _crossGhost;              // 全局幽灵：挂在画布顶层跟随指针
    private Border? _crossRing;             // 目标分组高亮圈（满员变红）

    /// <summary>拖动中：自由跟随指针（组件左上角 = 指针位置 − 按下时偏移），不做网格吸附。
    /// 用「上帧逻辑坐标 + 本帧偏移变化量」的纯增量更新：
    /// 不调 TransformToVisual（它会强制同步布局，指针事件被布局 pass 排队拖住 → 组件跟手慢）。</summary>
    private void OnMoveDrag(IWidgetView wig, Windows.Foundation.Point local)
    {
        if (_metrics == null || !_byUi.ContainsKey(wig)) return;

        // 第一次采样即按下时的相对偏移：此前组件未移动，local 恰好等于偏移量
        if (!_haveDragOffset || !ReferenceEquals(_dragging, wig))
        {
            _dragging = wig;
            _haveDragOffset = true;
            _dragOffset = local;
        }

        var el = (FrameworkElement)wig;
        Canvas.SetLeft(el, Canvas.GetLeft(el) + local.X - _dragOffset.X);
        Canvas.SetTop(el, Canvas.GetTop(el) + local.Y - _dragOffset.Y);
    }

    /// <summary>松手：把自由位置吸附到最近格（越界/与他人重叠则就近找空格），写回配置并落盘。</summary>
    private void OnMoveEnd(IWidgetView wig)
    {
        _haveDragOffset = false;
        _dragging = null;

        var m = _metrics;
        if (m == null || !_byUi.TryGetValue(wig, out var w)) return;

        var el = (FrameworkElement)wig;
        var step = m.CellSize + m.CellGap;
        var col = (int)Math.Round((Canvas.GetLeft(el) - m.PadLeft) / step);
        var row = (int)Math.Round((Canvas.GetTop(el) - m.PadTop) / step);

        if (!m.Fits(col, row, w.ColSpan, w.RowSpan)
            || _widgets.Any(o => !ReferenceEquals(o, w) && Overlaps(col, row, w.ColSpan, w.RowSpan, o)))
        {
            var fallback = FindFreeSlot(col, row, w.ColSpan, w.RowSpan, w);
            if (fallback == null) return;   // 整个画布都放不下：保持原样
            (col, row) = fallback.Value;
        }

        w.Col = col;
        w.Row = row;
        Canvas.SetLeft(el, m.Left(col));
        Canvas.SetTop(el, m.Top(row));
        SaveLayout();
    }

    private void SaveLayout()
    {
        _persist?.Invoke();
        if (_editMode) Edited?.Invoke();
    }

    // ==================== overlay 内跨分组拖动 ====================

    /// <summary>源分组排序指针飞出边界时，宿主在画布顶层接管跟随指针的全局幽灵 + 目标分组高亮。</summary>
    private void OnCrossDragMoved(LauncherWidget wig, AppEntry app, Point local)
    {
        if (!_byUi.ContainsKey(wig)) return;

        // 新一轮拖动（源分组变化）：清掉旧视觉，以当前分组为源重建
        if (!ReferenceEquals(_crossSource, wig))
        {
            ClearCrossDragVisuals();
            _crossSource = wig;
        }

        // 全局幽灵：与组内幽灵同款构图，挂在画布顶层（透明不拦命中）
        if (_crossGhost == null)
        {
            _crossGhost = wig.CreateDragGhostVisual();
            if (_crossGhost != null)
            {
                _crossGhost.IsHitTestVisible = false;
                _stage.Children.Add(_crossGhost);
            }
        }
        if (_crossRing == null)
        {
            _crossRing = new Border
            {
                IsHitTestVisible = false,
                CornerRadius = new CornerRadius(Math.Max(0, _style.Frame.CornerRadius) + 2),
                BorderThickness = new Thickness(2),
                Background = UiColor.Brush("#3B82F6", 0.10),
            };
            _stage.Children.Add(_crossRing);
        }

        // 指针相对源分组的坐标 → 画布坐标（源分组是 _stage 的直接子元素）
        var stageP = new Point(Canvas.GetLeft(wig) + local.X, Canvas.GetTop(wig) + local.Y);
        if (_crossGhost != null)
        {
            Canvas.SetLeft(_crossGhost, stageP.X - _crossGhost.Width / 2);
            Canvas.SetTop(_crossGhost, stageP.Y - _crossGhost.Height / 2);
        }

        var target = HitWidgetFast(stageP);
        if (target == null || ReferenceEquals(target, wig) || target is not LauncherWidget)
        {
            // 指针不在其它分组上（待办面板不能收应用）：只拖幽灵，不高亮
            _crossRing.Visibility = Visibility.Collapsed;
            return;
        }
        var launcher = (LauncherWidget)target;

        if (!_byUi.TryGetValue(launcher, out var w)) return;
        var full = w.Apps.Count >= LayoutValidator.Capacity(w, _style);
        _crossRing.Visibility = Visibility.Visible;
        _crossRing.BorderBrush = UiColor.Brush(full ? "#DC3545" : "#3B82F6", 0.95);   // 满员红、可放蓝
        var tx = Canvas.GetLeft(launcher);
        var ty = Canvas.GetTop(launcher);
        Canvas.SetLeft(_crossRing, tx - 2);
        Canvas.SetTop(_crossRing, ty - 2);
        _crossRing.Width = Math.Max(0, launcher.ActualWidth + 4);
        _crossRing.Height = Math.Max(0, launcher.ActualHeight + 4);
    }

    /// <summary>跨组拖动松手：把应用从源分组移入指针下的目标分组（按落点格插入）并落盘重绘。</summary>
    private void OnCrossDragEnded(LauncherWidget wig, AppEntry app, Point local)
    {
        ClearCrossDragVisuals();
        if (_metrics == null || !_byUi.TryGetValue(wig, out var srcW)) return;

        var stageP = new Point(Canvas.GetLeft(wig) + local.X, Canvas.GetTop(wig) + local.Y);
        var target = HitWidgetFast(stageP);
        if (target == null || ReferenceEquals(target, wig) || target is not LauncherWidget) return;
        var launcher = (LauncherWidget)target;
        if (!_byUi.TryGetValue(launcher, out var dstW)) return;

        var capacity = LayoutValidator.Capacity(dstW, _style);
        if (dstW.Apps.Count >= capacity)
        {
            StatusNotified?.Invoke($"分组已放满 {capacity} 个应用，放不进去了");
            return;
        }

        if (!srcW.Apps.Remove(app.Id)) return;   // 应用不在源分组：防御

        // 落点格换算成目标分组局部坐标 → 插入索引（限幅到现有应用数内）
        var tLocal = new Point(stageP.X - Canvas.GetLeft(launcher), stageP.Y - Canvas.GetTop(launcher));
        var idx = Math.Clamp(launcher.HitTileIndex(tLocal), 0, dstW.Apps.Count);
        dstW.Apps.Insert(idx, app.Id);
        Log.Info($"[cross-drag] {app.Name}: {srcW.Id} -> {dstW.Id}@{idx}");

        SaveLayout();
        Render();
    }

    /// <summary>跨组拖动被取消（指针回源/系统打断）：只清宿主视觉，分组归属不动。</summary>
    private void OnCrossDragCancelled(LauncherWidget wig) => ClearCrossDragVisuals();

    private void ClearCrossDragVisuals()
    {
        _crossSource = null;
        if (_crossGhost != null)
        {
            _stage.Children.Remove(_crossGhost);
            _crossGhost = null;
        }
        if (_crossRing != null)
        {
            _stage.Children.Remove(_crossRing);
            _crossRing = null;
        }
    }

    // ==================== overlay 内右键菜单 ====================

    /// <summary>分组右键：添加程序 / 打开设置 / 删除分组。</summary>
    private void OnWidgetMenu(IWidgetView wig, Point pos)
    {
        if (!_byUi.TryGetValue(wig, out var w)) return;
        var el = (FrameworkElement)wig;

        // 待办面板：没有应用/设置入口，只提供删除
        if (w.Type == "todo")
        {
            var todoMenu = new MenuFlyout();
            var deleteTodo = new MenuFlyoutItem { Text = "删除待办面板", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 53, 69)) };
            deleteTodo.Click += (_, _) => RemoveWidget(w);
            todoMenu.Items.Add(deleteTodo);
            todoMenu.ShowAt(el, pos);
            return;
        }

        // 文件窗：添加文件/文件夹（进设置弹窗）或删除
        if (w.Type == "file")
        {
            var fileMenu = new MenuFlyout();

            var addFile = new MenuFlyoutItem { Text = "添加文件 / 文件夹…" };
            addFile.Click += (_, _) => OpenWidgetSettingsRequested?.Invoke(w);
            fileMenu.Items.Add(addFile);

            var fileSettings = new MenuFlyoutItem { Text = "打开设置" };
            fileSettings.Click += (_, _) => OpenWidgetSettingsRequested?.Invoke(w);
            fileMenu.Items.Add(fileSettings);

            fileMenu.Items.Add(new MenuFlyoutSeparator());

            var deleteFile = new MenuFlyoutItem { Text = "删除文件窗", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 53, 69)) };
            deleteFile.Click += (_, _) => RemoveWidget(w);
            fileMenu.Items.Add(deleteFile);

            fileMenu.ShowAt(el, pos);
            return;
        }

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

        menu.ShowAt(el, pos);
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

    /// <summary>文件窗条目右键：打开 / 打开所在文件夹 / 移除（红色）。</summary>
    private void OnFileMenu(FileWidget wig, FileEntry entry, Point pos)
    {
        if (!_byUi.TryGetValue(wig, out var w)) return;
        var menu = new MenuFlyout();

        var isDir = Directory.Exists(entry.Path);
        var open = new MenuFlyoutItem { Text = isDir ? "在资源管理器中打开" : "打开" };
        open.Click += (_, _) => AppLauncher.LaunchPath(entry.Path, () => CloseRequested?.Invoke());
        menu.Items.Add(open);

        if (!isDir && !string.IsNullOrWhiteSpace(entry.Path))
        {
            var parent = Path.GetDirectoryName(entry.Path);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                var reveal = new MenuFlyoutItem { Text = "打开所在文件夹" };
                reveal.Click += (_, _) => AppLauncher.LaunchPath(parent);
                menu.Items.Add(reveal);
            }
        }

        menu.Items.Add(new MenuFlyoutSeparator());

        var remove = new MenuFlyoutItem { Text = "移除", Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 220, 53, 69)) };
        remove.Click += (_, _) =>
        {
            w.Files.RemoveAll(f => string.Equals(f.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
            SaveLayout();
            Render();
        };
        menu.Items.Add(remove);

        menu.ShowAt(wig, pos);
    }

    // ==================== 右下角拖拽调尺寸 ====================

    private void OnResizeDrag(IWidgetView wig, double width, double height)
    {
        if (_metrics == null) return;
        var el = (FrameworkElement)wig;
        // 实时预览：连续跟手，直接改 UI 尺寸（不落盘、不吸附）。
        // 逐帧量化会让 1px 位移不响应、阈值边沿来回跳（65px 一格）——正是「点不动 / 抖动」的
        // 来源。吸附只在松手的 OnResizeEnd 做一次。图标格子由组件内部 FitTilesToContent 按
        // 「网格边长 × 占格数」上限收缩，外部宽度连续变化不会再撑大图标。
        el.Width = Math.Max(60, width);
        el.Height = Math.Max(60, height);
    }

    private void OnResizeEnd(IWidgetView wig)
    {
        if (!_byUi.TryGetValue(wig, out var w) || _metrics == null) return;
        var m = _metrics;
        var el = (FrameworkElement)wig;
        var step = m.CellSize + m.CellGap;
        var (spX, spY) = _style.IconSpanFor(w);
        var wantCols = SnapToSpan((int)Math.Round((el.Width - m.CellGap) / step), spX, m.Columns - w.Col);
        var wantRows = SnapToSpan((int)Math.Round((el.Height - m.CellGap) / step), spY, m.Rows - w.Row);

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
                el.Width = Math.Max(1, m.Width(w.ColSpan));
                el.Height = Math.Max(1, m.Height(w.RowSpan));
                return;
            }
        }

        Canvas.SetLeft(el, m.Left(w.Col));
        Canvas.SetTop(el, m.Top(w.Row));
        el.Width = Math.Max(1, m.Width(w.ColSpan));
        el.Height = Math.Max(1, m.Height(w.RowSpan));
        SaveLayout();
        Render();
    }

    /// <summary>把「想拉的格数」吸附到占格数的整数倍（≥1，且不超过剩余可放的最大格数）。
    /// 保证内部分格 ColSpan/spanX 整除：图标格恒为「网格边长 × 占格数」，尺寸不再抖动。</summary>
    private static int SnapToSpan(int raw, int span, int maxCols)
    {
        span = Math.Max(1, span);
        var maxMultiple = Math.Max(1, (maxCols / span) * span);
        var snapped = (int)Math.Round((double)Math.Max(1, raw) / span) * span;
        return Math.Max(1, Math.Min(snapped, maxMultiple));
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

    /// <summary>底色画刷。
    /// 不透明模式（毛玻璃开 / 设置窗预览）：背景色与不透明度始终取配置值（浅色主题也如此），
    /// 开晕影时用径向渐变（中心透、四周渐深），否则平色。
    /// 透明模式（毛玻璃关的 overlay）：返回 null 表示不画纯色（透出窗口背板的 TranslucentTintBackdrop），
    /// 仅当开了晕影时返回「中心全透 → 四周染背景色」的渐变叠层，保留边缘加深效果。</summary>
    private Brush? BuildBackground(bool translucent)
    {
        var o = _cfg.Overlay;

        if (!translucent)
        {
            var opacity = Math.Max(o.BackgroundOpacity, _bgFloor);   // 编辑模式预览保底，真实 overlay 直接用配置值
            var inner = UiColor.Parse(o.Background, opacity);
            if (!o.Vignette || o.VignetteStrength <= 0)
                return new SolidColorBrush(inner);
            var edge = UiColor.Parse(o.Background, Math.Min(1, opacity + o.VignetteStrength));
            return VignetteBrush(inner, edge);
        }

        // 透明直透模式：中心不染色（窗外内容直接可见），只保留晕影对四周的染色
        if (!o.Vignette || o.VignetteStrength <= 0)
            return null;

        var seeThrough = UiColor.Parse(o.Background, 0);
        var edgeTint = UiColor.Parse(o.Background, Math.Min(1, o.VignetteStrength));
        return VignetteBrush(seeThrough, edgeTint);
    }

    /// <summary>中心 inner、四周 edge 的径向渐变画刷（晕影用）。</summary>
    private static RadialGradientBrush VignetteBrush(Windows.UI.Color inner, Windows.UI.Color edge)
    {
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

    /// <summary>按配置刷新背景图画刷（缓存画刷，路径/不透明度变化才重建）。
    /// 返回是否有背景图要显示到画布上。</summary>
    private bool UpdateBackgroundImage()
    {
        var o = _cfg.Overlay;
        if (string.IsNullOrWhiteSpace(o.BackgroundImage))
        {
            _lastBgImage = "";
            _bgImageBrush = null;
            return false;
        }

        if (_bgImageBrush == null
            || !string.Equals(_lastBgImage, o.BackgroundImage, StringComparison.OrdinalIgnoreCase))
        {
            _lastBgImage = o.BackgroundImage;
            _bgImageBrush = null;
            var image = LoadBackgroundImage(_lastBgImage);
            if (image == null) return false;
            _bgImageBrush = new ImageBrush
            {
                ImageSource = image,
                Stretch = Stretch.UniformToFill,   // 等比覆盖：不变形，可能裁边
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center,
            };
        }

        _bgImageBrush!.Opacity = Math.Clamp(o.BackgroundImageOpacity, 0, 1);
        return true;
    }

    /// <summary>构造背景图（异步解码，不阻塞 UI）。文件缺失 / 解码失败返回 null。</summary>
    private static BitmapImage? LoadBackgroundImage(string path)
    {
        if (!File.Exists(path))
        {
            Log.Info($"background image missing: {path}");
            return null;
        }
        try
        {
            var bmp = new BitmapImage(new Uri(path))
            {
                // 壁纸级大图限到 4K 解码，避免满内存解码超大原图
                DecodePixelWidth = 3840,
            };
            bmp.ImageFailed += (_, _) => Log.Info($"background image failed to decode: {path}");
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Error("background image load failed: " + ex.Message);
            return null;
        }
    }

    private void DrawGridLines(GridMetrics m)
    {
        // 浅色主题下网格线用深色（默认白线在浅底上看不见），并抬高到可辨的不透明度
        var light = UiColor.IsLight(_cfg.Theme);
        var lineColor = light ? "#1A1F26" : _cfg.Overlay.GridLineColor;
        var lineOpacity = light ? Math.Max(_cfg.Overlay.GridLineOpacity, 0.14) : _cfg.Overlay.GridLineOpacity;
        var lineBrush = UiColor.Brush(lineColor, lineOpacity);

        // 网格线必须与组件共用同一套边界（ContentRight/ContentBottom = 内容右/下缘）：
        // 若画到 Left(Columns)/Top(Rows) 会多外飘 1 个间距，右/下边框比左/上多出一格，
        // 组件整体就显得偏左上（这也是四边边距一致的保证）。
        var contentRight = m.ContentRight;
        var contentBottom = m.ContentBottom;

        var count = Math.Max(1, m.Columns);
        for (var i = 0; i <= count; i++)
        {
            var x = i == count ? contentRight : m.Left(i);
            var line = new Line
            {
                X1 = x, Y1 = m.Top(0), X2 = x, Y2 = contentBottom,
                Stroke = lineBrush,
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }

        for (var j = 0; j <= m.Rows; j++)
        {
            var y = j == m.Rows ? contentBottom : m.Top(j);
            var line = new Line
            {
                X1 = m.Left(0), Y1 = y, X2 = contentRight, Y2 = y,
                Stroke = lineBrush,
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }
    }

    // ==================== 编辑模式：新建分组 ====================

    /// <summary>新建分组并铺到第一个空位（画布满时放到原点，渲染层会吸附）。
    /// 默认 6×6 格：当前组件规格下约能放 9 个应用，避免新框很快被塞满。</summary>
    public WidgetInstance AddWidget(string type = "apps", int cols = 6, int rows = 6)
    {
        var id = (type == "todo" ? "todo" : type == "file" ? "file" : "w") + Guid.NewGuid().ToString("N")[..6];
        var candidate = new WidgetInstance
        {
            Id = id,
            Type = type,
            Title = type switch { "todo" => "待办", "file" => "文件窗", _ => "分组" },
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
        var caption = target switch
        {
            LauncherWidget => "放入此分组",
            FileWidget => "放入文件窗",
            _ => "拖到分组或文件窗上",
        };
        if (e.DragUIOverride != null) e.DragUIOverride.Caption = caption;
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
                StatusNotified?.Invoke("请把 exe / 快捷方式拖到某个分组上（文件窗可放任意文件 / 文件夹）");
                return;
            }

            if (widget.Type == "todo")
            {
                StatusNotified?.Invoke("待办面板不能放文件，请拖到分组或文件窗上");
                return;
            }

            // 文件窗：文件 / 文件夹都收，直接进 Files 列表（去重）
            if (widget.Type == "file")
            {
                var addedFiles = AddDroppedToFileWidget(widget, items);
                if (addedFiles)
                {
                    Render();
                    Edited?.Invoke();
                    SaveLayout();
                    StatusNotified?.Invoke("已放入文件窗（点按文件/文件夹即可打开）");
                }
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

    /// <summary>把拖入的任意文件 / 文件夹加进文件窗（去重，返回是否新增了条目）。</summary>
    private static bool AddDroppedToFileWidget(WidgetInstance w, IReadOnlyList<Windows.Storage.IStorageItem> items)
    {
        var added = false;
        foreach (var item in items)
        {
            var path = item switch
            {
                Windows.Storage.StorageFile f => f.Path,
                Windows.Storage.StorageFolder d => d.Path,
                _ => null,
            };
            if (string.IsNullOrWhiteSpace(path)) continue;
            string full;
            try { full = Path.GetFullPath(path); }
            catch { continue; }
            if (w.Files.Any(x => string.Equals(x.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
            w.Files.Add(new FileEntry { Name = "", Path = full });
            added = true;
        }
        return added;
    }

    /// <summary>按画布坐标命中最上层组件。</summary>
    private IWidgetView? HitWidget(Windows.Foundation.Point p)
    {
        foreach (var wig in _stage.Children.OfType<IWidgetView>())
        {
            var el = (FrameworkElement)wig;
            var pos = el.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (p.X >= pos.X && p.X <= pos.X + el.ActualWidth
                && p.Y >= pos.Y && p.Y <= pos.Y + el.ActualHeight)
                return wig;
        }
        return null;
    }

    /// <summary>算术命中最上层组件：直接用 Canvas 坐标 + ActualSize 判断。
    /// 跨组拖动在每帧移动里高频调用，不能用 TransformToVisual（强制布局 → 跟手变卡）。
    /// 组件都是 _stage 的直接子元素、且只经 Canvas.SetLeft/Top 定位，算术结果等价。</summary>
    private IWidgetView? HitWidgetFast(Windows.Foundation.Point p)
    {
        IWidgetView? hit = null;
        foreach (var wig in _stage.Children.OfType<IWidgetView>())
        {
            var el = (FrameworkElement)wig;
            var x = Canvas.GetLeft(el);
            var y = Canvas.GetTop(el);
            if (p.X >= x && p.X <= x + el.ActualWidth
                && p.Y >= y && p.Y <= y + el.ActualHeight)
                hit = wig;   // 后添加的在顶层：持续覆盖，取最后命中的
        }
        return hit;
    }
}
