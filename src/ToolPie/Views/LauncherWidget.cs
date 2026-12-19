using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using ToolPie.Config;
using ToolPie.Services;
using Windows.Foundation;

namespace ToolPie.Views;

/// <summary>分组组件：内部按占格数排布图标（colSpan × rowSpan 个格子）。
/// 按住分组空白处可拖动移动；按住内部程序按钮拖动可排序。</summary>
public sealed class LauncherWidget : UserControl, IWidgetView
{
    private const double DragThreshold = 10; // 进入拖拽/排序的最小位移：小于它的松手视为单击
    private const double SortFloatScale = 1.05; // 长按进入排序时源格浮起的固定缩放（悬停放大配置已取消，排序浮起保留）

    private readonly WidgetStyleConfig _s;
    private readonly string _theme;
    private readonly int _animMs;
    // 分组常态/悬停画笔字段已移除：分组本身不做悬停变色
    private readonly int _spanX = 1;
    private readonly int _spanY = 1;
    // 图标格的自然边长 = 网格边长 × 占格数：图标像素只由网格边长锚点决定，
    // 不随组件宽度拉伸（拖大组件只会塞进更多格子/留白，图标本身不变大）。
    private readonly double _gridTileX, _gridTileY;
    private readonly WidgetInstance _widget;
    private readonly IReadOnlyList<AppEntry> _apps;
    private readonly Action? _onCellClick;
    private readonly Grid _grid = new();
    private FrameworkElement _root = null!;
    private Grid? _contentGrid;      // 内容区（header+格子）：内部格子自适应尺寸的分母来源
    private bool _resizeActive;
    private Windows.Foundation.Point _resizeStart;
    private double _resizeStartW, _resizeStartH;
    private Button _settingsBtn = null!;   // header 设置按钮（hover 组件时才显示）
    private Border _grip = null!;          // 右下角拖拽手柄（hover 组件时才显示）

    // ---- 格子画刷：构造时算一次，建所有格子共享（不再逐格 new UI 资源）----
    private readonly SolidColorBrush _cellFlat, _cellFlatBorder, _cellHover, _cellHoverBorder;

    // ---- 拖拽状态 ----
    private Point _pressPoint;      // 按钮排序：按下位置，移动超过阈值即进入排序
    private bool _dragActive;       // 拖动整个分组
    private bool _sortActive;       // 拖动框内按钮排序
    private Action? _pendingClick;  // 当前按下按钮的单击动作：根接管捕获后系统 Click 不再发，启动由根补发

    // ---- 拖动排序视觉层：幽灵跟随 + 目标格占位提示 ----
    private readonly Canvas _dragLayer = new() { IsHitTestVisible = false };
    private Grid? _ghost;           // 跟随指针的半透明图标
    private Border? _slot;          // 目标格深色占位框（放下位置提示）
    private Button? _sortSource;    // 正在被拖的源按钮
    private int _overTarget = -1;   // 最近一次指针所在格索引（松手落位用）
    private int _lastLoggedOver = -2;   // 诊断：上次记录的命中格，仅用于抑制重复日志
    private Button? _pressButton;   // 排序候选：最后一次左键按下的按钮
    private bool _crossActive;      // 排序中指针飞出了本组边界：接力已在宿主（全局幽灵+目标高亮）手中

    /// <summary>拖拽移动中：参数为相对本组件左上角的坐标。</summary>
    public event Action<IWidgetView, Point>? MoveDrag;
    public event Action<IWidgetView>? MoveEnd;
    public event Action? AppsReordered;

    // ---- 跨分组拖动交接：排序指针飞出本组边界时，把接力交给宿主画全局幽灵并在松手时移动应用 ----
    /// <summary>跨分组拖动中（指针在本组边界外）：参数为应用与相对本组件左上角的坐标。</summary>
    public event Action<LauncherWidget, AppEntry, Point>? CrossDragMoved;
    /// <summary>跨分组拖动松手（指针仍在边界外）：宿主据此把应用移入指针下的目标分组。</summary>
    public event Action<LauncherWidget, AppEntry, Point>? CrossDragEnded;
    /// <summary>跨分组拖动被取消：宿主清理全局幽灵/高亮。</summary>
    public event Action<LauncherWidget>? CrossDragCancelled;

    // ---- overlay 内右键菜单 / header / 尺寸拖拽 ----
    /// <summary>分组右键（空白处或 header）：由宿主弹出分组菜单。</summary>
    public event Action<IWidgetView, Point>? WidgetMenuRequested;
    /// <summary>分组内快捷方式右键：参数为应用与指针位置。</summary>
    public event Action<LauncherWidget, AppEntry, Point>? AppMenuRequested;
    /// <summary>点击 header 的设置按钮。</summary>
    public event Action<IWidgetView>? HeaderSettingsClicked;
    /// <summary>右下角拖拽调尺寸：参数为拖拽后的宽高（像素）。</summary>
    public event Action<IWidgetView, double, double>? ResizeDrag;
    public event Action<IWidgetView>? ResizeEnd;

    /// <summary>编辑模式下点击内部程序触发的回调（设置窗口用它打开分组设置）。</summary>
    public WidgetInstance Model => _widget;
    public IReadOnlyList<AppEntry> AppsList => _apps;

    public LauncherWidget(
        WidgetInstance widget,
        IReadOnlyList<AppEntry> apps,
        double cellSize,
        WindowConfig cfg,
        WidgetStyleConfig style,
        Action closeOverlay,
        Action? onCellClick = null)
    {
        _s = style;
        _theme = cfg.Theme;
        _animMs = Math.Clamp(cfg.Overlay.AnimationMs, 0, 1000);
        _widget = widget;
        _apps = apps;
        _onCellClick = onCellClick;

        // 单个组件的大小以「格子数」表达：优先用本分组的 IconSpan，否则跟随全局配置
        (_spanX, _spanY) = _s.IconSpanFor(widget);
        var cols = Math.Max(1, widget.ColSpan / _spanX);
        var rows = Math.Max(1, widget.RowSpan / _spanY);

        // 浅色主题白底/深色主题用配置色——这一组画刷在构造里算一次，建格全部共享
        var lightCells = UiColor.IsLight(_theme);
        _cellFlat = lightCells ? UiColor.Brush("#FFFFFF", 0.92) : UiColor.Brush(_s.Cell.Background, _s.Cell.BackgroundOpacity);
        _cellFlatBorder = lightCells ? UiColor.Brush("#9AA1AA", 0.30) : UiColor.Brush(_s.Cell.BorderColor, _s.Cell.BorderOpacity);
        _cellHover = lightCells ? UiColor.Brush("#FFFFFF", 1.00) : UiColor.Brush(_s.Hover.Background, _s.Hover.BackgroundOpacity);
        _cellHoverBorder = lightCells ? UiColor.Brush("#3B82F6", 1.00) : UiColor.Brush(_s.Hover.BorderColor, _s.Hover.BorderOpacity);

        Background = UiColor.Brush("#000000", 0);

        _grid.ColumnSpacing = Math.Max(0, _s.Layout.CellSpacing);
        _grid.RowSpacing = Math.Max(0, _s.Layout.CellSpacing);
        // 格子以「画布 cellSize × 占格数」为初值；真实可用宽/高在布局后由
        // FitTilesToContent 按内容区（去掉 frame 内边距/间距）重算，保证整行列都放得下。
        var tileW = Math.Max(1, cellSize * _spanX);
        var tileH = Math.Max(1, cellSize * _spanY);
        _gridTileX = tileW;
        _gridTileY = tileH;
        _grid.HorizontalAlignment = HorizontalAlignment.Stretch;
        _grid.VerticalAlignment = VerticalAlignment.Stretch;
        for (var c = 0; c < cols; c++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(tileW) });
        for (var r = 0; r < rows; r++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(tileH) });
        _grid.SizeChanged += (_, _) => FitTilesToContent();

        var placed = 0;
        foreach (var app in apps.Take(cols * rows))
        {
            var cell = CreateCell(app, cellSize, cfg.Behavior, closeOverlay, _onCellClick);
            Grid.SetColumn(cell, placed % cols);
            Grid.SetRow(cell, placed / cols);
            _grid.Children.Add(cell);
            placed++;
        }

        // 浅色主题下分组用浅色玻璃卡片：白底 + 极淡深灰细描边（透光不显硬线）。
        // 分组本身不做悬停变色，反馈交给内部格子；深色主题仍用配置里的描边/底色。
        var light = UiColor.IsLight(_theme);
        var frameBorder = light ? UiColor.Brush("#2E3A48", Math.Min(Math.Max(_s.Frame.BorderOpacity, 0.15), 0.35))
            : UiColor.Brush(_s.Frame.BorderColor, _s.Frame.BorderOpacity);
        var frameBg = light ? UiColor.Brush("#FFFFFF", Math.Max(_s.Frame.BackgroundOpacity, 0.80))
            : UiColor.Brush(_s.Frame.Background, _s.Frame.BackgroundOpacity);

        // 内容区：header（标题 + 设置按钮）+ 应用格子
        var contentGrid = new Grid();
        var showHeader = _s.Header.Show && _s.Header.Height > 0;
        if (showHeader)
        {
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(10, _s.Header.Height)) });
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var header = BuildHeader();
            Grid.SetRow(header, 0);
            contentGrid.Children.Add(header);
            Grid.SetRow(_grid, 1);
        }
        contentGrid.Children.Add(_grid);

        // 顶缘高光线：卡片顶部一条 1px 亮线，模拟"受光"的玻璃边缘；
        // 浅色主题下白线会在白底上糊掉，只在深色主题加。
        var frameLayers = new Grid();
        frameLayers.Children.Add(contentGrid);
        if (!light)
        {
            var radius = Math.Max(0, _s.Frame.CornerRadius);
            frameLayers.Children.Add(new Border
            {
                Height = 1,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(radius, 1, radius, 0),
                Background = UiColor.Brush("#FFFFFF", 0.09),
                IsHitTestVisible = false,
            });
        }

        var frame = new Border
        {
            Child = frameLayers,
            CornerRadius = new CornerRadius(_s.Frame.CornerRadius),
            BorderBrush = frameBorder,
            BorderThickness = new Thickness(_s.Frame.ShowBorder ? _s.Frame.BorderThickness : 0),
            Background = frameBg,
            Padding = new Thickness(Math.Max(0, _s.Layout.BoxPadding)),
        };
        _contentGrid = contentGrid;

        _root = BuildOuter(frame);

        // 最外层：分组本体 + 右下角尺寸拖拽手柄（设置按钮/手柄 hover 时才显示）
        var host = new Grid();
        host.Children.Add(_root);
        _grip = BuildGrip();
        host.Children.Add(_grip);
        // 拖动排序的幽灵/占位层：挂最顶，IsHitTestVisible=false 不拦任何命中
        host.Children.Add(_dragLayer);
        Content = host;
        AttachHoverReveal(host);

        // 长按「分组空白处」→ 拖动移动整个框
        _root.PointerPressed += OnRootPressed;
        // 移动/释放/取消用 handledEventsToo 注册：ButtonBase 按下时会捕获按钮自身指针，
        // 并把冒泡上来的移动/释放事件标为已处理，普通 += 监听会被堵死（正是"点击后拖不起来"的根因）。
        // handledEventsToo 不受 Handled 影响，事件只要到达根就必达——排序与组拖同构的前提才成立。
        _root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnRootMoved), true);
        _root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnRootReleased), true);
        _root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnRootCanceled), true);
        _root.RightTapped += OnRootRightTapped;
    }

    /// <summary>内部应用格尺寸：上限 = 图标格自然边长（网格边长 × 占格数，cellSize 锚点），
    /// 只在内容区放不下时按 (可用宽 − (列数−1)×列间距)/列数 收缩，保证整行列完整不裁切。
    /// 外层 frame 的 BoxPadding / border / glow 会吃掉可用宽度——若格子总宽按画布尺度算满，
    /// 必然比内容区宽（实测 468 vs 444），所以用 fit 兜底收缩；但收缩不得超过自然边长，
    /// 图标像素只跟网格边长绑定、不随组件尺寸浮动。
    /// 值有变化才赋值并触发重排，避免 SizeChanged 无限循环。</summary>
    private void FitTilesToContent()
    {
        var cols = _grid.ColumnDefinitions.Count;
        var rows = _grid.RowDefinitions.Count;
        if (cols <= 0 || rows <= 0) return;

        // 可用宽 = contentGrid 真实内容宽（已是 widget − glow/border − BoxPadding×2）。
        // 注意不能用 _grid.ActualWidth：格子列定义固定宽的和若超过可用宽，Grid 仍按
        // 定义宽 arrange（返回期望值 468），用它做分母永远算不出需要收缩的尺寸。
        var availW = _contentGrid?.ActualWidth ?? 0;
        var availH = _contentGrid?.ActualHeight ?? 0;
        if (_s.Header.Show && _s.Header.Height > 0) availH = Math.Max(0, availH - Math.Max(10, _s.Header.Height));
        if (availW < 4 || availH < 4) return;       // 布局未完成时跳过

        var gap = Math.Max(0, _s.Layout.CellSpacing);
        // 图标格像素 = 网格边长 × 占格数（cellSize 锚点），组件多宽都不把图标撑大。
        // fit 只在内容区放不下天然大小时按下限收缩（BoxPadding/border/glow 吃掉的那部分）。
        // 旧逻辑取 (availW-gaps)/cols 让图标随组件尺寸浮动，且占格数整除取整时（如 2 格组件
        // 从 8 格拉到 9 格、cols 仍=4）会把格子撑到 132px（比 114px 大 14%），一松手又跳回，
        // 就是「有时变大、有时又变回去」的来源。
        var colW = Math.Max(1, Math.Min(_gridTileX, (availW - gap * (cols - 1)) / cols));
        var rowH = Math.Max(1, Math.Min(_gridTileY, (availH - gap * (rows - 1)) / rows));

        var dirty = false;
        for (var c = 0; c < cols; c++)
        {
            if (Math.Abs(_grid.ColumnDefinitions[c].Width.Value - colW) > 0.5)
            {
                _grid.ColumnDefinitions[c].Width = new GridLength(colW);
                dirty = true;
            }
        }
        for (var r = 0; r < rows; r++)
        {
            if (Math.Abs(_grid.RowDefinitions[r].Height.Value - rowH) > 0.5)
            {
                _grid.RowDefinitions[r].Height = new GridLength(rowH);
                dirty = true;
            }
        }
        if (dirty)
            Log.Info($"[widget] tiles fit content: {cols}x{rows} cell={colW:0.#}x{rowH:0.#} avail={availW:0.}x{availH:0.}");
    }

    /// <summary>分组 header：强调色块 + 标题（半粗、加字距）+ 右侧设置按钮。
    /// 精修排版：标题加大加粗、字距拉开；齿轮换乘真实图标；底部一条发丝分隔线。</summary>
    private FrameworkElement BuildHeader()
    {
        var header = new Grid
        {
            Height = Math.Max(10, _s.Header.Height),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleSize = Math.Clamp(_s.Header.FontSize, 8, 40);
        var light = UiColor.IsLight(_theme);

        // 分组"身份标"：标题前的小强调圆角块，给每组分一个可辨认的锚点
        var mark = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(2),
            Background = UiColor.Brush("#5B9CFF", 0.9),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 9, 0),
        };
        Grid.SetColumn(mark, 0);
        header.Children.Add(mark);

        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_widget.Title) ? _widget.Id : _widget.Title,
            FontSize = titleSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = 40,                   // 0.4em 微字距：大字标题立刻有出版感
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, light ? 0.88 : 0.92)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        // 设置按钮：真实图标（不是字符），更小更收敛，悬停呈圆角胶囊
        var settingsBtn = new Button
        {
            Content = new SymbolIcon { Symbol = Symbol.Setting },
            Width = Math.Max(20, _s.Header.Height * 0.62),
            Height = Math.Max(20, _s.Header.Height * 0.62),
            Padding = new Thickness(0),
            Background = UiColor.Brush("#000000", 0),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(settingsBtn, 2);
        header.Children.Add(settingsBtn);
        settingsBtn.Click += (_, _) => HeaderSettingsClicked?.Invoke(this);
        // 齿轮右键也弹分组菜单
        settingsBtn.RightTapped += (_, _) => WidgetMenuRequested?.Invoke(this, new Point(0, 0));
        // 默认隐藏：鼠标悬停到组件上才浮现（见 AttachHoverReveal）
        _settingsBtn = settingsBtn;
        _settingsBtn.Opacity = 0;
        _settingsBtn.IsHitTestVisible = false;

        // 标题区与内容区的发丝分隔线：比悬浮一片多一层结构
        var divider = new Border
        {
            Height = 1,
            Background = UiColor.Brush(light ? "#1A1D21" : "#FFFFFF", light ? 0.09 : 0.055),
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(4, 0, 4, 0),
            IsHitTestVisible = false,
        };
        Grid.SetColumnSpan(divider, 3);
        header.Children.Add(divider);

        return header;
    }

    /// <summary>右下角尺寸拖拽手柄：默认隐藏（Opacity 0），但命中区域常驻——指针微移触发
    /// host 的 PointerExited 时不再被置为 IsHitTestVisible=false，保证落点永远能按下。</summary>
    private Border BuildGrip()
    {
        var grip = new Border
        {
            Width = 20,
            Height = 20,
            Background = UiColor.Brush("#000000", 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(5),
            Child = new TextBlock
            {
                Text = "◢",
                FontSize = 15,
                Foreground = new SolidColorBrush(UiColor.LabelText(_theme, 0.45)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        grip.PointerEntered += (_, _) =>
        {
            grip.Background = UiColor.Brush("#7FA3D9", 0.25);
            ToolPie.Native.Win32.SetCursor(ToolPie.Native.Win32.LoadCursor(IntPtr.Zero, ToolPie.Native.Win32.OCR_SIZENWSE));
        };
        grip.PointerExited += (_, _) =>
        {
            grip.Background = UiColor.Brush("#000000", 0);
            ToolPie.Native.Win32.SetCursor(ToolPie.Native.Win32.LoadCursor(IntPtr.Zero, 32512)); // IDC_ARROW
        };
        grip.PointerPressed += OnGripPressed;
        grip.PointerMoved += OnGripMoved;
        grip.PointerReleased += OnGripReleased;
        grip.PointerCanceled += OnGripReleased;
        grip.Opacity = 0;
        grip.IsHitTestVisible = true;   // 常驻命中：仅用 Opacity 控制显示，隐藏时也能按住开拖
        return grip;
    }

    /// <summary>设置按钮与拖拽手柄：悬停组件时显示、真正离开才隐藏。
    /// WinUI 指针在父↔子元素间移动会反复触发 Enter/Exit，Exit 用坐标判断是否真的离开组件，
    /// 避免在格子/标题上移动时装饰闪烁。
    /// 手柄命中常驻（BuildGrip 里 IsHitTestVisible=true），这里只切 Opacity：指针微移导致的
    /// 瞬时 Exit 不会把它变成“不可点”，右下角永远能按下开拖。</summary>
    private void AttachHoverReveal(Grid host)
    {
        void SetVisible(bool visible)
        {
            if (_settingsBtn != null)
            {
                _settingsBtn.Opacity = visible ? 1 : 0;
                _settingsBtn.IsHitTestVisible = visible;
            }
            _grip.Opacity = visible ? 1 : 0;
        }

        host.PointerEntered += (_, _) => SetVisible(true);
        host.PointerExited += (_, e) =>
        {
            var p = e.GetCurrentPoint(host).Position;
            if (p.X < 0 || p.Y < 0 || p.X > host.ActualWidth || p.Y > host.ActualHeight)
                SetVisible(false);
        };
    }

    private void OnRootRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // 快捷方式上的右键交给它自己的处理器（见 CreateCell）
        if (FindParent<Button>(e.OriginalSource as DependencyObject) is Button appBtn && appBtn.Tag is AppEntry app)
        {
            AppMenuRequested?.Invoke(this, app, e.GetPosition(this));
            e.Handled = true;
            return;
        }
        WidgetMenuRequested?.Invoke(this, e.GetPosition(this));
        e.Handled = true;
    }

    // ==================== 分组整体拖动 ====================

    private void OnRootPressed(object sender, PointerRoutedEventArgs e)
    {
        // 右键交给 RightTapped 弹菜单，不触发拖动
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;

        // 按在内部按钮上：排序（按住即拖）的候选在按钮自身 Pressed 里记录
        if (FindParent<Button>(e.OriginalSource as DependencyObject) != null) return;

        // 按分组空白处：先清残留排序视觉再进入整框拖动
        ResetSortVisuals();
        _dragActive = true;
        _root.CapturePointer(e.Pointer);
    }

    private void OnRootMoved(object sender, PointerRoutedEventArgs e)
    {
        // ---- 分组整体拖动 ----
        if (_dragActive)
        {
            MoveDrag?.Invoke(this, e.GetCurrentPoint(this).Position);
            return;
        }

        // ---- 按钮排序：与组拖完全同构。激活时把指针捕获到 _root，之后移动/松手
        // 事件直达根、必然送达，不依赖指针实际落在哪个元素上——跟手范围覆盖整个 overlay ----
        if (!_sortActive)
        {
            if (_pressButton == null) return;
            // hover 移动也会持续触发 PointerMoved：没按住左键绝不进排序
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _pressButton = null; return; }
            var p = e.GetCurrentPoint(_pressButton).Position;
            if (Math.Abs(p.X - _pressPoint.X) + Math.Abs(p.Y - _pressPoint.Y) < DragThreshold) return;

            _sortSource = _pressButton;
            _overTarget = IndexOf(_sortSource);
            _sortActive = true;
            _root.CapturePointer(e.Pointer);     // 接管指针：和组拖同款，松手/取消必达根
            _grid.IsHitTestVisible = false;      // 排序中按钮不参与命中：掠过时无 hover 闪烁卡顿
            _sortSource.Opacity = 0.45;          // 源格变暗：示意"被拿起"
            // 源格压平回底色：拖拽期间描边只属于跟手的幽灵，避免"源格 + 幽灵"两层框打架
            _sortSource.Background = _cellFlat;
            _sortSource.BorderBrush = _cellFlatBorder;
            AnimateScale(_sortSource, SortFloatScale);
            PositionGhost(e);
            return;
        }

        // ---- 跨组拖动：排序中指针飞出本组边界，把接力交给宿主画全局幽灵/目标高亮 ----
        var pos = e.GetCurrentPoint(this).Position;
        var inside = pos.X >= 0 && pos.Y >= 0 && pos.X <= ActualWidth && pos.Y <= ActualHeight;
        if (_crossActive)
        {
            if (inside)
            {
                // 指针回到组内：交还组内排序——通知宿主撤掉全局幽灵，本组重新接管幽灵/占位
                _crossActive = false;
                CrossDragCancelled?.Invoke(this);
            }
            else
            {
                CrossDragMoved?.Invoke(this, (AppEntry)_sortSource!.Tag, pos);
                return;
            }
        }
        else if (!inside)
        {
            // 初次飞出边界：撤掉组内幽灵/占位，切换跨组拖动并交给宿主
            _crossActive = true;
            ClearDragLayer();
            CrossDragMoved?.Invoke(this, (AppEntry)_sortSource!.Tag, pos);
            return;
        }

        // 排序中：幽灵始终跟随指针，目标格显示占位提示
        PositionGhost(e);
        var over = HitIndex(_grid, e.GetCurrentPoint(_grid).Position);
        if (over != _lastLoggedOver)
        {
            Log.Info($"[sort] MOVE over={over} srcIdx={IndexOf(_sortSource!)} pos={e.GetCurrentPoint(_grid).Position}");
            _lastLoggedOver = over;
        }
        var srcIdx = IndexOf(_sortSource!);
        if (over >= 0 && over != srcIdx)
        {
            _overTarget = over;
            UpdateSlot(over);
        }
        else
        {
            _overTarget = -1;
            HideSlot();
        }
    }

    private void OnRootReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragActive)
        {
            _dragActive = false;
            _root.ReleasePointerCaptures();
            MoveEnd?.Invoke(this);
            return;
        }

        _root.ReleasePointerCaptures();

        if (_sortActive)
        {
            EndSort(e);
            return;
        }

        // 未进入排序 = 普通单击：按钮的 Click 手势已因根接管捕获而失效，启动由这里补发
        var click = _pendingClick;
        _pendingClick = null;
        _pressButton = null;
        click?.Invoke();
    }

    /// <summary>指针交互被系统打断（失焦/取消捕获）：组拖与排序整轮撤销，不留残留。</summary>
    private void OnRootCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragActive)
        {
            _dragActive = false;
            _root.ReleasePointerCaptures();
            MoveEnd?.Invoke(this);
        }
        if (_sortActive)
        {
            var src = _sortSource!;
            ClearDragLayer();
            RestoreSource(src);
            _sortActive = false;
            _sortSource = null;
            _overTarget = -1;
            _grid.IsHitTestVisible = true;
            if (_crossActive)
            {
                _crossActive = false;
                CrossDragCancelled?.Invoke(this);
            }
        }
        _root.ReleasePointerCaptures();
        _pendingClick = null;   // 被打断：不补发单击
        _pressButton = null;
    }

    /// <summary>排序结算：以拖动过程中最后一次高亮的目标格落位（与幽灵/占位提示所见即所得），
    /// 不再在松手瞬间用指针坐标重新求格——那会引入与拖动过程不一致的坐标换算误差。</summary>
    private void EndSort(PointerRoutedEventArgs e)
    {
        var src = _sortSource!;
        if (_crossActive)
        {
            // 跨组拖动松手：不在本组换位，把应用 + 松手坐标交给宿主移到目标组并整树重绘
            var app = (AppEntry)src.Tag;
            var pos = e.GetCurrentPoint(this).Position;
            _crossActive = false;
            ClearDragLayer();
            RestoreSource(src);
            _grid.IsHitTestVisible = true;
            _root.ReleasePointerCaptures();
            _sortActive = false;
            _sortSource = null;
            _overTarget = -1;
            _pressButton = null;
            _pendingClick = null;
            Log.Info($"[sort] cross END app={app.Name} pos={pos}");
            CrossDragEnded?.Invoke(this, app, pos);
            return;
        }

        var srcIdx = IndexOf(src);
        var over = _overTarget;   // 拖动中实时高亮的格 = 用户看到的占位提示
        if (over < 0)
        {
            // 拖动中从未落到其它格：可能一直压在源格（拖起又落回）或拖出网格外。
            // 用松手瞬间的现场命中区分：落在原格 = 单击；网格外/空白 = 整轮取消。
            var fresh = HitIndex(_grid, e.GetCurrentPoint(_grid).Position);
            if (fresh == srcIdx) over = srcIdx;
        }
        Log.Info($"[sort] END srcIdx={srcIdx} over={over} pointerGrid={e.GetCurrentPoint(_grid).Position}");
        var landed = over >= 0 && over != srcIdx;

        ClearDragLayer();              // 幽灵 + 占位框先撤
        RestoreSource(src);
        _grid.IsHitTestVisible = true;
        _root.ReleasePointerCaptures();   // 归还指针捕获（与组拖结束对称）
        _sortActive = false;
        _sortSource = null;
        _overTarget = -1;
        _pressButton = null;
        var click = _pendingClick;        // 根接管捕获后系统不补发 Click：单击动作由这里统一结算
        _pendingClick = null;

        if (landed)
        {
            // 松手结算 =「与幽灵标记的目标格真·互换」：源格图标 <-> 目标格图标原地交换。
            // 关键：不能做 Children[srcIdx] = tgtEl 这类下标原位替换 — UIElementCollection 对
            // 「集合里已存在的元素」做下标赋值时会被摘除再插入，索引互相干扰、落位不可控；
            // 这里把整个 children 顺序取出来交换后整体重建，顺序必然精确反映互换结果。
            Log.Info($"[sort] SWAP {srcIdx} <-> {over}");
            var order = _grid.Children.ToList();
            (order[srcIdx], order[over]) = (order[over], order[srcIdx]);
            _grid.Children.Clear();
            foreach (var el in order) _grid.Children.Add(el);
            ResetCellPositions();     // 重摆：children 顺序即格子位置，与列表一致
            FinishSort(src);
        }
        else if (over == srcIdx)
        {
            click?.Invoke();   // 拖起后又落回原格 = 普通单击，补发启动
        }
        // over < 0（从未离开源格/网格外）＝整轮取消，什么都不做
    }

    // ==================== 右下角拖拽调尺寸 ====================

    private void OnGripPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        e.Handled = true;
        _resizeActive = true;
        _resizeStart = e.GetCurrentPoint(this).Position;
        _resizeStartW = ActualWidth;
        _resizeStartH = ActualHeight;
        ((FrameworkElement)sender).CapturePointer(e.Pointer);
    }

    private void OnGripMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizeActive) return;
        e.Handled = true;
        var pos = e.GetCurrentPoint(this).Position;
        var w = Math.Max(60, _resizeStartW + pos.X - _resizeStart.X);
        var h = Math.Max(60, _resizeStartH + pos.Y - _resizeStart.Y);
        ResizeDrag?.Invoke(this, w, h);
    }

    private void OnGripReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizeActive) return;
        _resizeActive = false;
        ((FrameworkElement)sender).ReleasePointerCaptures();
        ResizeEnd?.Invoke(this);
        e.Handled = true;
    }

    // ==================== 内部按钮拖动排序 ====================

    /// <summary>图标尚未缓存/解码失败时的后台补齐：先显字母占位符，提取放到后台线程，
    /// 完成后经本控件 DispatcherQueue 回 UI 线程解码换图，不在 UI 线程同步做 Shell 提取。
    /// BitmapImage 解码失败是「异步 ImageFailed 事件」而非构造异常——坏缓存会把字母清掉后
    /// 留下一张永远渲染不出的空白图，必须挂 ImageFailed 兜底：无效化缓存并重试（有界）。</summary>
    private async void LoadIconLate(Grid iconBox, AppEntry app, string path, int attempt = 0)
    {
        var dq = DispatcherQueue;
        string? file = null;
        try
        {
            file = await Task.Run(() => IconService.GetCachedIconPath(path));
            if (file == null)
            {
                // 提取失败会以 null 缓存进 Lazy（避免反复提取），瞬时故障就永远停在这里了。
                // 首次失败时清掉计划、延时重试一次给第二次机会。
                if (attempt == 0)
                {
                    IconService.InvalidateCache(path);
                    await Task.Delay(1500);
                    file = await Task.Run(() => IconService.GetCachedIconPath(path));
                }
                if (file == null) return;
            }
            dq?.TryEnqueue(TrySwap);
        }
        catch (Exception ex)
        {
            Log.Warn($"icon late-load failed: {ex.Message}");
        }

        void TrySwap()
        {
            if (iconBox == null || file == null) return;
            try
            {
                var bmp = new BitmapImage(new Uri(file));
                var img = new Image { Stretch = Stretch.Uniform, Source = bmp };
                img.ImageFailed += (_, _) => Recover(decoded: true);
                iconBox.Children.Clear();
                iconBox.Children.Add(img);
                Log.Info($"icon late-load swap: '{path}'");
            }
            catch (Exception ex)
            {
                Log.Warn($"icon swap failed, invalidating cache: {ex.Message}");
                Recover(decoded: false);
            }
        }

        void Recover(bool decoded)
        {
            if (decoded) Log.Warn($"icon decode ImageFailed, re-extract: '{path}'");
            IconService.InvalidateCache(path);
            iconBox.Children.Clear();
            if (attempt >= 2)
            {
                Log.Warn($"icon retry exhausted, keep letter placeholder: '{path}'");
                ShowLetter(iconBox, app);
                return;
            }
            ShowLetter(iconBox, app);
            LoadIconLate(iconBox, app, path, attempt + 1);
        }
    }

    /// <summary>圆形底 + 名称首字母占位：图标不可用时的兜底，避免整格空白。返回字母块供尺寸联动。</summary>
    private TextBlock? ShowLetter(Grid iconBox, AppEntry app)
    {
        var side = iconBox.Width > 0 ? iconBox.Width : 60;
        var letter = string.IsNullOrWhiteSpace(app.Name) ? "?" : char.ToUpperInvariant(app.Name[0]).ToString();
        var lightTheme = UiColor.IsLight(_theme);
        iconBox.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Fill = UiColor.Brush(lightTheme ? "#2E3A48" : "#8FA3C4", 0.95),
        });
        var tb = new TextBlock
        {
            Text = letter,
            FontSize = Math.Max(10, side * 0.5),
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = UiColor.Brush(lightTheme ? "#FFFFFF" : "#0C1320", 0.95),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        iconBox.Children.Add(tb);
        return tb;
    }

    private FrameworkElement CreateCell(AppEntry app, double cellSize, BehaviorConfig behavior, Action closeOverlay, Action? onCellClick)
    {
        var showLabel = _s.Cell.ShowLabel;
        var ratio = Math.Clamp(_s.Cell.LabelHeightRatio, 0.05, 0.45);
        var fontRatio = Math.Clamp(_s.Cell.LabelFontRatio, 0.20, 0.90);

        // 组件实际尺寸 ≈ 单格 × 占格数（真实尺寸以 SizeChanged 为准，这里只给初值）
        var approxH = cellSize * _spanY;
        var labelHeight = showLabel ? approxH * ratio : 0;

        var source = IconService.GetCachedBitmap(app.Path);   // 仅盘上已缓存时同步解码；缺失走占位+后台补齐
        var initialSide = Math.Max(8, approxH - labelHeight);
        var iconBox = new Grid
        {
            Width = initialSide,
            Height = initialSide,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        TextBlock? letterText = null;
        if (source != null)
        {
            var img = new Image { Stretch = Stretch.Uniform, Source = source };
            img.ImageFailed += (_, _) =>
            {
                // 盘上文件通过结构校验但解码仍失败（坏 IDAT 等）：清掉换字母占位 + 重提取，
                // 杜绝「快速路径拿到坏图 → 空白格无兜底」。
                Log.Warn($"icon fast-path decode failed: '{app.Path}'");
                IconService.InvalidateCache(app.Path);
                iconBox.Children.Clear();
                letterText = ShowLetter(iconBox, app);
                LoadIconLate(iconBox, app, app.Path);
            };
            iconBox.Children.Add(img);
        }
        else
        {
            // 缓存未命中：先字母占位，后台提取完成后换图
            letterText = ShowLetter(iconBox, app);
            LoadIconLate(iconBox, app, app.Path);
        }

        var content = new Grid();
        TextBlock? name = null;
        RowDefinition? labelRow = null;

        if (showLabel)
        {
            // 上：图标区（占满剩余高度）；下：名称区（高度在 SizeChanged 里按组件真实高度算）
            labelRow = new RowDefinition { Height = new GridLength(labelHeight) };
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(labelRow);

            name = new TextBlock
            {
                Text = app.Name,
                FontSize = Math.Clamp(labelHeight * fontRatio, 8, 400),
                LineHeight = labelHeight,               // 行高跟名称区高度一致，单行不会溢出
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                CharacterSpacing = 40,                  // 微字距小标签：克制的小字是高级感的来源
                Opacity = 0.9,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UiColor.Brush(UiColor.IsLight(_theme) ? "#1A1D21" : "#FFFFFF", 0.9),
            };

            Grid.SetRow(iconBox, 0);
            Grid.SetRow(name, 1);
            content.Children.Add(iconBox);
            content.Children.Add(name);
        }
        else
        {
            // 不显示名称：图标独占整格
            content.Children.Add(iconBox);
        }

        // 图标/名称尺寸按「按钮真实尺寸」等比推导，函数定义见下方 button 创建之后
        //（不用 content 自己的 SizeChanged：栅格首轮布局期间 content 会被以极小的中间尺寸测量，
        //  若那是最后一次事件，图标就被钉死成格子中央的小圆点）

        // 浅色主题：格子白底、边框降到半透明淡灰（玻璃处理，不再显硬线），高亮用强调蓝；
        // 画刷在构造里算过一份，全组共享（light 这一行是 CreateCell 里 letter/文字用到的）
        var light = UiColor.IsLight(_theme);
        var flat = _cellFlat;
        var flatBorder = _cellFlatBorder;
        var hover = _cellHover;
        var hoverBorder = _cellHoverBorder;

        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(2),
            Background = flat,
            BorderBrush = flatBorder,
            BorderThickness = new Thickness(_s.Cell.ShowBorder ? _s.Frame.BorderThickness : 0),
            CornerRadius = new CornerRadius(_s.Frame.CornerRadius),
            Tag = app,
        };

        // 图标尺寸走按钮真实尺寸：布局变化即重算，加载完成兜底一次最终尺寸。
        // 按钮的 ActualWidth/ActualHeight 永远是布局完成后的真实值。
        void ApplyTileSize()
        {
            var bw = button.ActualWidth - 4;   // 按钮内边距 2×2
            var bh = button.ActualHeight - 4;
            if (bw < 4 || bh < 4) return;

            var lh = showLabel ? Math.Min(bh * ratio, bh * 0.4) : 0;
            if (labelRow != null) labelRow.Height = new GridLength(lh);
            if (name != null)
            {
                name.FontSize = Math.Clamp(lh * fontRatio, 8, 400);
                name.LineHeight = lh;
            }

            var availH = Math.Max(0, bh - lh);
            var side = Math.Min(bw, availH) * 0.88;   // 略让出瓷片边缘，图标不顶着边框
            if (side < 4) return;
            iconBox.Width = side;
            iconBox.Height = side;
            if (letterText != null) letterText.FontSize = Math.Max(10, side * 0.45);
        }
        button.SizeChanged += (_, _) => ApplyTileSize();
        button.Loaded += (_, _) => ApplyTileSize();

        // 名称被省略（或干脆不显示）时，悬停用浮层补全
        if (_s.Cell.HoverTooltip)
            ToolTipService.SetToolTip(button, app.Name);

        // 同时改主题资源键：让系统自带的 hover 过渡也用我们的颜色，
        // 否则控件模板的视觉状态动画会盖掉直接赋值。
        button.Resources["ButtonBackground"] = flat;
        button.Resources["ButtonBackgroundPointerOver"] = hover;
        button.Resources["ButtonBorderBrush"] = flatBorder;
        button.Resources["ButtonBorderBrushPointerOver"] = hoverBorder;

        button.PointerEntered += (_, _) =>
        {
            // 悬停只高亮；浮动（缩放浮起）留在长按进入排序时
            button.Background = hover;
            button.BorderBrush = hoverBorder;
        };
        button.PointerExited += (_, _) =>
        {
            if (!_sortActive) AnimateScale(button, 1);   // 排序中移出格子不取消浮动
            button.Background = flat;
            button.BorderBrush = flatBorder;
        };

        // 排序与单击的按下/移动/释放全部由分组根统一接管（与整框拖动同构）：按下即把指针捕获到根，
        // 之后移动/松手/取消必达根，与按钮自身手势、指针实际位置彻底解耦。按钮只负责记录按下
        // 候选、登记"该按钮被单击时应做的事"，根在松手时统一补发（系统 Click 因捕获接管不再触发）。
        // 必须用 AddHandler(handledEventsToo:true) 注册按下：ButtonBase 类处理器会劫持按下事件并标为
        // 已处理，普通 += 的实例监听根本不会被调用（候选记录不上 → 拖不起来）。
        button.AddHandler(UIElement.PointerPressedEvent,
            new PointerEventHandler((s, e) =>
            {
                if (e.GetCurrentPoint(button).Properties.IsRightButtonPressed) return;
                ResetSortVisuals();   // 上次排序被系统打断的残留视觉：先清干净再开始
                _pressButton = button;
                _pressPoint = e.GetCurrentPoint(button).Position;
                _pendingClick = () =>
                {
                    if (onCellClick != null) onCellClick();   // 编辑模式：打开分组设置
                    else AppLauncher.Launch(app, behavior, behavior.CloseAfterLaunch ? closeOverlay : null);
                };
                // 接管指针：同整框拖动，移动/释放/取消必达根。优先抢到根；
                // 若 ButtonBase 仍攥着指针不肯放，退而捕获按钮自身——移动/释放/取消同样冒泡到根
                // （上面的 handledEventsToo 兜底，绝不会被 Handled 吞掉）。
                if (!_root.CapturePointer(e.Pointer)) button.CapturePointer(e.Pointer);
            }),
            true);

        return button;
    }

    /// <summary>彻底复位一次排序状态/视觉。上次排序若被系统打断（失焦/取消），
    /// 源按钮会留下半透明残留，下次任何按钮按下时先调它，保证拖拽永远能重新开始。</summary>
    private void ResetSortVisuals()
    {
        // 不管残留是哪个按钮（_sortSource 可能已丢），逐个扫描恢复所有变暗的格子
        foreach (var child in _grid.Children)
            if (child is Button b && b.Opacity < 1) RestoreSource(b);
        if (_sortSource != null) RestoreSource(_sortSource);
        _dragLayer.Children.Clear();
        _ghost = null;
        _slot = null;
        _sortSource = null;
        _sortActive = false;
        _pendingClick = null;
        _overTarget = -1;
        _pressPoint = default;
        _pressButton = null;
        if (_crossActive)
        {
            _crossActive = false;
            CrossDragCancelled?.Invoke(this);   // 上轮跨组拖动被打断：宿主清掉全局幽灵/高亮
        }
        _grid.IsHitTestVisible = true;   // 排序中会临时关掉命中，复位时一并恢复
    }

    /// <summary>创建跟手的幽灵：复刻真实格子的瓷片构图（同圆角 + 同比例留白），
    /// 图标再包一层同圆角裁切 —— 边框圆角 = 图标圆角，消除界面上的错位感。</summary>
    private Grid BeginGhost(Button src)
    {
        var g = BuildDragGhostVisual(src);
        _dragLayer.Children.Add(g);
        _ghost = g;
        return g;
    }

    /// <summary>跨分组拖动时宿主调用的幽灵构建：与组内幽灵完全同构，但直接返回给宿主挂到画布顶层。</summary>
    public Grid CreateDragGhostVisual()
        => _sortSource == null ? new Grid() : BuildDragGhostVisual(_sortSource);

    /// <summary>纯构建：按源按钮尺寸/图标生成幽灵 Grid，不挂任何父级（调用方决定放到哪层）。</summary>
    private Grid BuildDragGhostVisual(Button src)
    {
        var w = Math.Max(1, src.ActualWidth);
        var h = Math.Max(1, src.ActualHeight);
        var radius = Math.Max(0, _s.Frame.CornerRadius);
        var ghost = new Grid { Width = w, Height = h, Opacity = 0.85, IsHitTestVisible = false };

        // 瓷片底：与真实格子同款（同圆角），强调描边只在这里出现
        ghost.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(radius),
            Background = _cellHover,
            BorderBrush = _cellHoverBorder,
            BorderThickness = new Thickness(1),
        });

        // 图标：与格子内同比例留白（88%），外面用同圆角 Layer 裁切出与边框一致的圆角
        var side = Math.Min(w - 4, h - 4) * 0.88;
        if (side > 4)
        {
            var plate = new Border
            {
                CornerRadius = new CornerRadius(radius),
                Width = side,
                Height = side,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var icon = FindChild<Image>(src);
            if (icon != null)
            {
                plate.Child = new Image { Source = icon.Source, Stretch = Stretch.Uniform };
            }
            else
            {
                var app = (AppEntry)src.Tag;
                plate.Background = UiColor.Brush(UiColor.IsLight(_theme) ? "#2E3A48" : "#8FA3C4", 0.45);
                plate.Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(app.Name) ? "?" : app.Name[..1].ToUpperInvariant(),
                    FontSize = Math.Max(10, side * 0.45),
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = UiColor.Brush(UiColor.IsLight(_theme) ? "#FFFFFF" : "#0C1320", 0.95),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
            }
            ghost.Children.Add(plate);
        }

        return ghost;
    }

    /// <summary>幽灵中心对齐指针（坐标相对本控件；拖层在 Content 层，坐标系一致）。</summary>
    private void PositionGhost(PointerRoutedEventArgs e)
    {
        var g = _ghost ?? BeginGhost(_sortSource!);
        var pos = e.GetCurrentPoint(this).Position;
        Canvas.SetLeft(g, pos.X - g.Width / 2);
        Canvas.SetTop(g, pos.Y - g.Height / 2);
    }

    /// <summary>在指定格子上显示深色占位框（放置位置提示）。</summary>
    private void UpdateSlot(int index)
    {
        if (_slot == null)
        {
            _slot = new Border
            {
                CornerRadius = new CornerRadius(_s.Frame.CornerRadius),
                Background = UiColor.Brush("#0B1220", 0.35),   // 深色半透明：虚拟占位
                BorderBrush = UiColor.Brush("#3B82F6", 0.85),  // 蓝描边：当前位置提示
                BorderThickness = new Thickness(1.5),
            };
            _dragLayer.Children.Add(_slot);
        }
        var cell = (FrameworkElement)_grid.Children[index];
        var b = cell.TransformToVisual(this).TransformBounds(new Rect(0, 0, cell.ActualWidth, cell.ActualHeight));
        Canvas.SetLeft(_slot, b.X + 2);
        Canvas.SetTop(_slot, b.Y + 2);
        _slot.Width = Math.Max(0, b.Width - 4);
        _slot.Height = Math.Max(0, b.Height - 4);
    }

    private void HideSlot()
    {
        if (_slot == null) return;
        _dragLayer.Children.Remove(_slot);
        _slot = null;
    }

    private void ClearDragLayer()
    {
        HideSlot();
        if (_ghost != null)
        {
            _dragLayer.Children.Remove(_ghost);
            _ghost = null;
        }
    }

    /// <summary>把拖起的源按钮恢复为普通外观（透明度/缩放/底色/描边）。</summary>
    private void RestoreSource(Button b)
    {
        b.Opacity = 1;
        AnimateScale(b, 1);
        b.Background = _cellFlat;
        b.BorderBrush = _cellFlatBorder;
    }

    private static T? FindChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) return null;
        if (root is T direct) return direct;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var hit = FindChild<T>(VisualTreeHelper.GetChild(root, i));
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>排序结束：按当前格子顺序（children 顺序）写回配置里的 Apps 顺序并落盘。</summary>
    private void FinishSort(Button source)
    {
        var ids = _grid.Children
            .Cast<Button>()
            .Select(b => ((AppEntry)b.Tag).Id)
            .ToList();
        _widget.Apps = ids;
        AppsReordered?.Invoke();
    }

    private int IndexOf(Button cell)
    {
        for (var i = 0; i < _grid.Children.Count; i++)
            if (ReferenceEquals(_grid.Children[i], cell)) return i;
        return -1;
    }

    private void ResetCellPositions()
    {
        var cols = Math.Max(1, _grid.ColumnDefinitions.Count);
        for (var i = 0; i < _grid.Children.Count; i++)
        {
            var cell = (FrameworkElement)_grid.Children[i];
            Grid.SetColumn(cell, i % cols);
            Grid.SetRow(cell, i / cols);
        }
    }

    /// <summary>按网格几何定位格子矩形（列定义宽 × 行定义高 + 间距），不动任何子元素状态。
    /// 排序中源格被 hover 缩放放大，TransformToVisual/ActualWidth 得到的边界会压进相邻格，
    /// 界线附近被误判回源格 → 邻格换位没反应。几何求值完全不受缩放影响。</summary>
    private static Rect CellLayoutRect(Grid grid, int index)
    {
        var el = (FrameworkElement)grid.Children[index];
        var col = Grid.GetColumn(el);
        var row = Grid.GetRow(el);
        var w = grid.ColumnDefinitions[col].Width.Value;
        var h = grid.RowDefinitions[row].Height.Value;
        var gx = Math.Max(0, grid.ColumnSpacing);
        var gy = Math.Max(0, grid.RowSpacing);
        return new Rect(col * (w + gx), row * (h + gy), w, h);
    }

    /// <summary>命中检测：按网格几何求每格矩形，优先返回包含该点的格子；都不包含则返回中心距离最近的格子。</summary>
    private static int HitIndex(Grid grid, Point local)
    {
        for (var i = 0; i < grid.Children.Count; i++)
        {
            var b = CellLayoutRect(grid, i);
            if (b.Contains(local)) return i;
        }

        double best = double.MaxValue;
        var index = 0;
        for (var i = 0; i < grid.Children.Count; i++)
        {
            var b = CellLayoutRect(grid, i);
            var cx = b.X + b.Width / 2;
            var cy = b.Y + b.Height / 2;
            var d = Math.Pow(cx - local.X, 2) + Math.Pow(cy - local.Y, 2);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }
        return index;
    }

    /// <summary>宿主跨组落盘用：按「相对本组件左上角」的坐标求目标格索引。
    /// 不能直接喂给 HitIndex（它吃的是 _grid 局部坐标，而 _grid 被 BoxPadding/header
    /// 垫出偏移）；这里用与 UpdateSlot 同款的格子边界换算（cell → 本组件视觉坐标），
    /// 命中/最近格语义与组内排序完全一致。返回 0..Children.Count-1。</summary>
    public int HitTileIndex(Point local)
    {
        if (_grid.Children.Count == 0) return 0;

        for (var i = 0; i < _grid.Children.Count; i++)
        {
            var cell = (FrameworkElement)_grid.Children[i];
            var b = cell.TransformToVisual(this).TransformBounds(new Rect(0, 0, cell.ActualWidth, cell.ActualHeight));
            if (b.Contains(local)) return i;
        }

        double best = double.MaxValue;
        var index = 0;
        for (var i = 0; i < _grid.Children.Count; i++)
        {
            var cell = (FrameworkElement)_grid.Children[i];
            var b = cell.TransformToVisual(this).TransformBounds(new Rect(0, 0, cell.ActualWidth, cell.ActualHeight));
            var cx = b.X + b.Width / 2;
            var cy = b.Y + b.Height / 2;
            var d = Math.Pow(cx - local.X, 2) + Math.Pow(cy - local.Y, 2);
            if (d < best)
            {
                best = d;
                index = i;
            }
        }
        return index;
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
        => VisualTree.FindParent<T>(d);

    /// <summary>缩放过渡；关闭动画时直接跳到目标值。</summary>
    private void AnimateScale(FrameworkElement el, double to)
    {
        if (!_s.Hover.Animation || _animMs <= 0)
        {
            var now = el.RenderTransform as ScaleTransform;
            if (now != null) { now.ScaleX = to; now.ScaleY = to; }
            return;
        }

        var st = el.RenderTransform as ScaleTransform;
        if (st == null)
        {
            st = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = st;
        }

        var sb = new Storyboard();
        var dur = new Duration(TimeSpan.FromMilliseconds(_animMs));

        // 缓出曲线：直给的线性缩放会显得"硬"，末尾减速才柔和
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var ax = new DoubleAnimation { To = to, Duration = dur, EasingFunction = ease };
        Storyboard.SetTarget(ax, st);
        Storyboard.SetTargetProperty(ax, "ScaleX");

        var ay = new DoubleAnimation { To = to, Duration = dur, EasingFunction = ease };
        Storyboard.SetTarget(ay, st);
        Storyboard.SetTargetProperty(ay, "ScaleY");

        sb.Children.Add(ax);
        sb.Children.Add(ay);
        sb.Begin();
    }

    /// <summary>柔光外圈：在实线边框外再套一层很淡的粗边，把锐利硬线化成软边。
    /// 浅色主题下强制淡化并换浅蓝灰（白柔光在浅底上会糊成浓重的白圈）。</summary>
    private FrameworkElement BuildOuter(Border frame)
    {
        if (!_s.Frame.Glow || _s.Frame.GlowThickness <= 0) return frame;

        var light = UiColor.IsLight(_theme);
        var glowColor = light ? "#8FA3C4" : _s.Frame.GlowColor;
        var glowOpacity = light ? Math.Min(_s.Frame.GlowOpacity, 0.15) : _s.Frame.GlowOpacity;

        return new Border
        {
            Child = frame,
            BorderBrush = UiColor.Brush(glowColor, glowOpacity),
            BorderThickness = new Thickness(_s.Frame.GlowThickness),
            CornerRadius = new CornerRadius(_s.Frame.CornerRadius + _s.Frame.GlowThickness),
            Background = UiColor.Brush("#000000", 0),
        };
    }
}