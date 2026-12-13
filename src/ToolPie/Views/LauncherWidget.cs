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
public sealed class LauncherWidget : UserControl
{
    private const double DragThreshold = 10; // 进入拖拽/排序的最小位移：小于它的松手视为单击

    private readonly WidgetStyleConfig _s;
    private readonly string _theme;
    private readonly int _animMs;
    // 分组常态/悬停画笔字段已移除：分组本身不做悬停变色
    private readonly int _spanX = 1;
    private readonly int _spanY = 1;
    private readonly WidgetInstance _widget;
    private readonly IReadOnlyList<AppEntry> _apps;
    private readonly Action? _onCellClick;
    private readonly Grid _grid = new();
    private FrameworkElement _root = null!;
    private bool _resizeActive;
    private Windows.Foundation.Point _resizeStart;
    private double _resizeStartW, _resizeStartH;

    // ---- 格子画刷：构造时算一次，建所有格子共享（不再逐格 new UI 资源）----
    private readonly SolidColorBrush _cellFlat, _cellFlatBorder, _cellHover, _cellHoverBorder;

    // ---- 拖拽状态 ----
    private Point _pressPoint;      // 按钮排序：按下位置，移动超过阈值即进入排序
    private bool _dragActive;       // 拖动整个分组
    private bool _sortActive;       // 拖动框内按钮排序
    private bool _suppressClick;    // 已进入排序，压住单击

    // ---- 拖动排序视觉层：幽灵跟随 + 目标格占位提示 ----
    private readonly Canvas _dragLayer = new() { IsHitTestVisible = false };
    private Grid? _ghost;           // 跟随指针的半透明图标
    private Border? _slot;          // 目标格深色占位框（放下位置提示）
    private Button? _sortSource;    // 正在被拖的源按钮
    private int _overTarget = -1;   // 最近一次指针所在格索引（松手落位用）
    private Button? _pressButton;   // 排序候选：最后一次左键按下的按钮

    /// <summary>拖拽移动中：参数为相对本组件左上角的坐标。</summary>
    public event Action<LauncherWidget, Point>? MoveDrag;
    public event Action<LauncherWidget>? MoveEnd;
    public event Action? AppsReordered;

    // ---- overlay 内右键菜单 / header / 尺寸拖拽 ----
    /// <summary>分组右键（空白处或 header）：由宿主弹出分组菜单。</summary>
    public event Action<LauncherWidget, Point>? WidgetMenuRequested;
    /// <summary>分组内快捷方式右键：参数为应用与指针位置。</summary>
    public event Action<LauncherWidget, AppEntry, Point>? AppMenuRequested;
    /// <summary>点击 header 的设置按钮。</summary>
    public event Action<LauncherWidget>? HeaderSettingsClicked;
    /// <summary>右下角拖拽调尺寸：参数为拖拽后的宽高（像素）。</summary>
    public event Action<LauncherWidget, double, double>? ResizeDrag;
    public event Action<LauncherWidget>? ResizeEnd;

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
        _cellFlat = lightCells ? UiColor.Brush("#FFFFFF", 0.92) : UiColor.Brush(_s.CellBackground, _s.CellBackgroundOpacity);
        _cellFlatBorder = lightCells ? UiColor.Brush("#9AA1AA", 0.30) : UiColor.Brush(_s.CellBorderColor, _s.CellBorderOpacity);
        _cellHover = lightCells ? UiColor.Brush("#FFFFFF", 1.00) : UiColor.Brush(_s.HoverBackground, _s.HoverBackgroundOpacity);
        _cellHoverBorder = lightCells ? UiColor.Brush("#3B82F6", 1.00) : UiColor.Brush(_s.HoverBorderColor, _s.HoverBorderOpacity);

        Background = UiColor.Brush("#000000", 0);

        _grid.ColumnSpacing = Math.Max(0, _s.CellSpacing);
        _grid.RowSpacing = Math.Max(0, _s.CellSpacing);
        // 格子固定为「CellSpan × 全局格边长」，与画布网格同尺度：
        // 各分组里的格子大小一致、保持正方，不再用星号拉伸导致尺度不一、错位
        var tileW = Math.Max(1, cellSize * _spanX);
        var tileH = Math.Max(1, cellSize * _spanY);
        _grid.HorizontalAlignment = HorizontalAlignment.Left;
        _grid.VerticalAlignment = VerticalAlignment.Top;
        for (var c = 0; c < cols; c++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(tileW) });
        for (var r = 0; r < rows; r++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(tileH) });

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
        var frameBorder = light ? UiColor.Brush("#2E3A48", Math.Min(Math.Max(_s.BorderOpacity, 0.15), 0.35))
            : UiColor.Brush(_s.BorderColor, _s.BorderOpacity);
        var frameBg = light ? UiColor.Brush("#FFFFFF", Math.Max(_s.BackgroundOpacity, 0.80))
            : UiColor.Brush(_s.Background, _s.BackgroundOpacity);

        // 内容区：header（标题 + 设置按钮）+ 应用格子
        var contentGrid = new Grid();
        var showHeader = _s.ShowHeader && _s.HeaderHeight > 0;
        if (showHeader)
        {
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(10, _s.HeaderHeight)) });
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var header = BuildHeader();
            Grid.SetRow(header, 0);
            contentGrid.Children.Add(header);
            Grid.SetRow(_grid, 1);
        }
        contentGrid.Children.Add(_grid);

        var frame = new Border
        {
            Child = contentGrid,
            CornerRadius = new CornerRadius(_s.CornerRadius),
            BorderBrush = frameBorder,
            BorderThickness = new Thickness(_s.ShowBorder ? _s.BorderThickness : 0),
            Background = frameBg,
            Padding = new Thickness(Math.Max(0, _s.BoxPadding)),
        };

        _root = BuildOuter(frame);

        // 最外层：分组本体 + 右下角尺寸拖拽手柄
        var host = new Grid();
        host.Children.Add(_root);
        var grip = new Border
        {
            Width = 16,
            Height = 16,
            Background = UiColor.Brush("#000000", 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            CornerRadius = new CornerRadius(4),
            Child = new TextBlock
            {
                Text = "◢",
                FontSize = 12,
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
        host.Children.Add(grip);
        // 拖动排序的幽灵/占位层：挂最顶，IsHitTestVisible=false 不拦任何命中
        host.Children.Add(_dragLayer);
        Content = host;

        // 长按「分组空白处」→ 拖动移动整个框
        _root.PointerPressed += OnRootPressed;
        _root.PointerMoved += OnRootMoved;
        _root.PointerReleased += OnRootReleased;
        _root.PointerCanceled += OnRootCanceled;
        _root.RightTapped += OnRootRightTapped;
    }

    /// <summary>分组 header：标题（居中）+ 右侧设置按钮（齿轮）。</summary>
    private FrameworkElement BuildHeader()
    {
        var header = new Grid
        {
            Height = Math.Max(10, _s.HeaderHeight),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_widget.Title) ? _widget.Id : _widget.Title,
            FontSize = Math.Clamp(_s.HeaderFontSize, 8, 40),
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, 0.85)),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        var settingsBtn = new Button
        {
            Content = "⚙",
            FontSize = Math.Clamp(_s.HeaderFontSize, 8, 40),
            Width = Math.Max(20, _s.HeaderHeight),
            Height = Math.Max(20, _s.HeaderHeight),
            Padding = new Thickness(0),
            Background = UiColor.Brush("#000000", 0),
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, 0.75)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        settingsBtn.Click += (_, _) => HeaderSettingsClicked?.Invoke(this);
        // 齿轮右键也弹分组菜单
        settingsBtn.RightTapped += (_, _) => WidgetMenuRequested?.Invoke(this, new Point(0, 0));
        Grid.SetColumn(settingsBtn, 1);
        header.Children.Add(settingsBtn);
        return header;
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
        // 仅处理组拖：排序的移动全部交给 OnHostMoved（挂在 overlay 根，覆盖整个 overlay，
        // 指针滑出分组卡片后幽灵依然跟手）。组拖有捕获、事件直达 _root，不会冒泡到 host。
        if (!_dragActive) return;
        MoveDrag?.Invoke(this, e.GetCurrentPoint(this).Position);
    }

    private void OnRootReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragActive) return;
        _dragActive = false;
        _root.ReleasePointerCaptures();
        MoveEnd?.Invoke(this);
    }

    /// <summary>组拖被系统打断（失焦/取消捕获）：整轮撤销。排序的取消由 OnHostCanceled 接管。</summary>
    private void OnRootCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragActive) return;
        _dragActive = false;
        _root.ReleasePointerCaptures();
        MoveEnd?.Invoke(this);
    }

    // ==================== 按钮排序（由 overlay 根 CanvasHost 统一驱动） ====================
    // 排序的移动/释放/取消都挂在 overlay 根上：指针无论滑到分组外的哪个角落，
    // 事件都冒泡到 CanvasHost（铺满 overlay），幽灵跟手与松手结算范围就是整个 overlay。

    /// <summary>由 CanvasHost（铺满 overlay）调用：把排序的移动/释放/取消接到 overlay 根。</summary>
    public void AttachHost(UIElement host)
    {
        host.PointerMoved += OnHostMoved;
        host.PointerReleased += OnHostReleased;
        host.PointerCanceled += OnHostCanceled;
    }

    private void OnHostMoved(object sender, PointerRoutedEventArgs e)
    {
        // 未进入排序：候选按钮按下后移动超阈值才激活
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
            _suppressClick = true;
            _grid.IsHitTestVisible = false;   // 排序中按钮不参与命中：避免掠过时 hover 闪烁卡顿，松手事件也必达根
            _sortSource.Opacity = 0.45;       // 源格变暗：示意"被拿起"
            AnimateScale(_sortSource, _s.HoverScale);
            PositionGhost(e);
            return;
        }

        // 排序中：幽灵始终跟随指针，目标格显示占位提示
        PositionGhost(e);
        var over = HitIndex(_grid, e.GetCurrentPoint(_grid).Position);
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

    private void OnHostReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_sortActive)
        {
            EndSort(e);
            return;
        }
        _pressButton = null;   // 未进入排序 = 普通单击，交回按钮 Click
    }

    /// <summary>排序被系统打断（失焦/取消捕获）：整轮撤销，不落位。</summary>
    private void OnHostCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (!_sortActive)
        {
            _pressButton = null;
            return;
        }
        var src = _sortSource!;
        ClearDragLayer();
        RestoreSource(src);
        _sortActive = false;
        _sortSource = null;
        _overTarget = -1;
        _suppressClick = false;
        _pressButton = null;
        _grid.IsHitTestVisible = true;
    }

    /// <summary>排序结算：以松手瞬间指针命中格落位（现场命中，不依赖缓存）。</summary>
    private void EndSort(PointerRoutedEventArgs e)
    {
        var src = _sortSource!;
        var srcIdx = IndexOf(src);
        var over = HitIndex(_grid, e.GetCurrentPoint(_grid).Position);
        var landed = over >= 0 && over != srcIdx;

        ClearDragLayer();              // 幽灵 + 占位框先撤
        RestoreSource(src);
        _grid.IsHitTestVisible = true;
        _sortActive = false;
        _sortSource = null;
        _overTarget = -1;
        _pressButton = null;

        if (landed)
        {
            // 落位：把按钮从源格挪到指针所在格
            _grid.Children.RemoveAt(srcIdx);
            var target = over > srcIdx ? over - 1 : over;
            _grid.Children.Insert(target, src);
            ResetCellPositions();
            FinishSort(src);
            _suppressClick = true;     // 真排过序：压住本次该按钮的 Click，避免顺手启动程序
        }
        else
        {
            _suppressClick = false;    // 拖回原格松手：当普通单击，放行 Click 启动
        }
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

    private FrameworkElement CreateCell(AppEntry app, double cellSize, BehaviorConfig behavior, Action closeOverlay, Action? onCellClick)
    {
        var showLabel = _s.CellShowLabel;
        var ratio = Math.Clamp(_s.CellLabelHeightRatio, 0.05, 0.45);
        var fontRatio = Math.Clamp(_s.CellLabelFontRatio, 0.20, 0.90);

        // 组件实际尺寸 ≈ 单格 × 占格数（真实尺寸以 SizeChanged 为准，这里只给初值）
        var approxH = cellSize * _spanY;
        var labelHeight = showLabel ? approxH * ratio : 0;

        var source = IconService.GetBitmap(app.Path);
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
            iconBox.Children.Add(new Image
            {
                Stretch = Stretch.Uniform,
                Source = source,
            });
        }
        else
        {
            // 图标提取失败（如 256 尺寸图标解析不出）时的占位：圆形底 + 名称首字母，避免整格空白
            var letter = string.IsNullOrWhiteSpace(app.Name) ? "?" : app.Name[..1].ToUpperInvariant();
            var lightTheme = UiColor.IsLight(_theme);
            letterText = new TextBlock
            {
                Text = letter,
                FontSize = Math.Max(10, initialSide * 0.5),
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UiColor.Brush(lightTheme ? "#FFFFFF" : "#0C1320", 0.95),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            iconBox.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Fill = UiColor.Brush(lightTheme ? "#2E3A48" : "#8FA3C4", 0.95),
            });
            iconBox.Children.Add(letterText);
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
                Opacity = 0.85,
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

        // 一切按「组件真实高度」等比推导：名称区高度、字号、行高、图标边长
        content.SizeChanged += (_, e) =>
        {
            var h = e.NewSize.Height;
            var lh = showLabel ? h * ratio : 0;

            if (labelRow != null) labelRow.Height = new GridLength(lh);
            if (name != null)
            {
                name.FontSize = Math.Clamp(lh * fontRatio, 8, 400);
                name.LineHeight = lh;
            }

            var availH = Math.Max(0, h - lh);
            var side = Math.Min(e.NewSize.Width, availH);   // 占满可用区域（去掉内边距后），不再额外缩水
            if (side < 4) return;
            iconBox.Width = side;
            iconBox.Height = side;
            if (letterText != null) letterText.FontSize = Math.Max(10, side * 0.45);
        };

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
            BorderThickness = new Thickness(_s.CellShowBorder ? _s.BorderThickness : 0),
            CornerRadius = new CornerRadius(_s.CornerRadius),
            Tag = app,
        };

        // 名称被省略（或干脆不显示）时，悬停用浮层补全
        if (_s.CellHoverTooltip)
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

        button.Click += (_, _) =>
        {
            if (_suppressClick || _sortActive) return;
            if (onCellClick != null)
            {
                onCellClick(); // 编辑模式：交给设置窗口打开分组设置
                return;
            }
            AppLauncher.Launch(app, behavior, behavior.CloseAfterLaunch ? closeOverlay : null);
        };

        // 排序的按下/移动/释放全部由分组根上的统一逻辑接管（OnRootMoved/Released），这样指针
        // 无论最终落在哪个按钮/空白上，松手事件都必然冒泡到根；按钮只负责记录按下候选。
        button.PointerPressed += (s, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsRightButtonPressed) return;
            ResetSortVisuals();   // 上次排序被系统打断的残留视觉：先清干净再开始
            _pressButton = button;
            _pressPoint = e.GetCurrentPoint(button).Position;
        };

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
        _suppressClick = false;
        _overTarget = -1;
        _pressPoint = default;
        _pressButton = null;
        _grid.IsHitTestVisible = true;   // 排序中会临时关掉命中，复位时一并恢复
    }

    /// <summary>创建半透明幽灵图标（底色框 + 图标/首字母），尺寸与原按钮一致，挂到最顶拖层。</summary>
    private Grid BeginGhost(Button src)
    {
        var w = Math.Max(1, src.ActualWidth);
        var h = Math.Max(1, src.ActualHeight);
        var ghost = new Grid { Width = w, Height = h, Opacity = 0.8 };
        ghost.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(_s.CornerRadius),
            Background = _cellHover,
            BorderBrush = _cellHoverBorder,
            BorderThickness = new Thickness(1),
        });
        var icon = FindChild<Image>(src);
        if (icon != null)
        {
            ghost.Children.Add(new Image
            {
                Source = icon.Source,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(2),
            });
        }
        else
        {
            var app = (AppEntry)src.Tag;
            ghost.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(app.Name) ? "?" : app.Name[..1].ToUpperInvariant(),
                FontSize = Math.Max(10, Math.Min(w, h) * 0.4),
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UiColor.Brush(UiColor.IsLight(_theme) ? "#FFFFFF" : "#0C1320", 0.95),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        _dragLayer.Children.Add(ghost);
        _ghost = ghost;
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
                CornerRadius = new CornerRadius(_s.CornerRadius),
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

    /// <summary>命中检测：优先返回包含该点的格子；都不包含则返回中心距离最近的格子。</summary>
    private static int HitIndex(Grid grid, Point local)
    {
        for (var i = 0; i < grid.Children.Count; i++)
        {
            var el = (FrameworkElement)grid.Children[i];
            var b = el.TransformToVisual(grid).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            if (b.Contains(local)) return i;
        }

        double best = double.MaxValue;
        var index = 0;
        for (var i = 0; i < grid.Children.Count; i++)
        {
            var el = (FrameworkElement)grid.Children[i];
            var b = el.TransformToVisual(grid).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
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
        if (!_s.HoverAnimation || _animMs <= 0)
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
        if (!_s.Glow || _s.GlowThickness <= 0) return frame;

        var light = UiColor.IsLight(_theme);
        var glowColor = light ? "#8FA3C4" : _s.GlowColor;
        var glowOpacity = light ? Math.Min(_s.GlowOpacity, 0.15) : _s.GlowOpacity;

        return new Border
        {
            Child = frame,
            BorderBrush = UiColor.Brush(glowColor, glowOpacity),
            BorderThickness = new Thickness(_s.GlowThickness),
            CornerRadius = new CornerRadius(_s.CornerRadius + _s.GlowThickness),
            Background = UiColor.Brush("#000000", 0),
        };
    }
}