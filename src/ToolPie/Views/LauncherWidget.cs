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
/// 长按分组空白处可拖动移动；长按内部程序按钮可拖动排序。</summary>
public sealed class LauncherWidget : UserControl
{
    private const int LongPressMs = 400;
    private const double DragThreshold = 10; // 手柄判定：按下移动超过它才不算长按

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

    // ---- 长按拖拽状态 ----
    private readonly DispatcherQueueTimer _pressTimer;
    private Action? _onLongPress;
    private bool _dragActive;   // 拖动整个分组
    private bool _sortActive;   // 拖动框内按钮排序
    private bool _sortMoved;    // 排序中是否真的移动过
    private bool _suppressClick;
    private bool _pressHandled; // 已进入拖拽/排序模式（后续事件不再食言）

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

        _pressTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _pressTimer.Interval = TimeSpan.FromMilliseconds(LongPressMs);
        _pressTimer.IsRepeating = false;
        _pressTimer.Tick += (_, _) =>
        {
            _pressTimer.Stop();
            _onLongPress?.Invoke();
        };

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
        Content = host;

        // 长按「分组空白处」→ 拖动移动整个框
        _root.PointerPressed += OnRootPressed;
        _root.PointerMoved += OnRootMoved;
        _root.PointerReleased += OnRootReleased;
        _root.PointerCanceled += OnRootReleased;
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

        // 按在内部按钮上：交给按钮自身处理（长按排序），不判为空白
        if (FindParent<Button>(e.OriginalSource as DependencyObject) != null) return;

        // 按下即拖：不再等 400ms 长按，指针一动就实时跟手
        _pressHandled = true;
        _dragActive = true;
        _root.CapturePointer(e.Pointer);
    }

    private void OnRootMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragActive)
        {
            var pos = e.GetCurrentPoint(this).Position;
            MoveDrag?.Invoke(this, pos);
            return;
        }

        if (!_pressHandled && _onLongPress != null)
        {
            var pos = e.GetCurrentPoint(this).Position;
            if (Math.Abs(pos.X) + Math.Abs(pos.Y) > DragThreshold) CancelPress();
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
        CancelPress();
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

    private void StartPress(Action onLongPress, PointerRoutedEventArgs e)
    {
        CancelPress();
        _pressHandled = false;
        _onLongPress = onLongPress;
        _pressTimer.Start();
    }

    private void CancelPress()
    {
        _pressTimer.Stop();
        _onLongPress = null;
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

        // 长按按钮 → 拖动排序；普通单击不受影响（只有真正进入排序才压住 Click）
        button.PointerPressed += (s, e) =>
        {
            StartPress(() =>
            {
                _sortActive = true;
                _sortMoved = false;
                _suppressClick = true;
                _pressHandled = true;
                button.CapturePointer(e.Pointer);
                button.Opacity = 0.55;
                AnimateScale(button, _s.HoverScale);   // 进入排序才浮动
                button.Background = hover;
                button.BorderBrush = hoverBorder;
            }, e);
        };
        button.PointerMoved += (s, e) =>
        {
            if (!_sortActive) return;
            var local = e.GetCurrentPoint(_grid).Position;
            var over = HitIndex(_grid, local);
            var idx = IndexOf(button);
            if (over < 0 || over == idx) return;

            // 把拖动中的按钮移到目标格：先移除再插入（目标在源之后要前移一格），位置实时跟随
            _grid.Children.RemoveAt(idx);
            var target = over > idx ? over - 1 : over;
            _grid.Children.Insert(target, button);
            ResetCellPositions();
            _sortMoved = true;
        };
        button.PointerReleased += (s, e) =>
        {
            CancelPress();
            if (_sortActive)
            {
                _sortActive = false;
                _suppressClick = false;
                button.ReleasePointerCaptures();
                button.Opacity = 1;
                AnimateScale(button, 1);   // 松手恢复
                button.Background = flat;
                button.BorderBrush = flatBorder;
                if (_sortMoved) FinishSort(button);
                // 长按未拖动：不拦 Click，交给系统在该按钮上补发这一次点击（避免双重启动）
            }
        };
        button.PointerCanceled += (s, e) =>
        {
            _sortActive = false;
            button.ReleasePointerCaptures();
            button.Opacity = 1;
            AnimateScale(button, 1);
            button.Background = flat;
            button.BorderBrush = flatBorder;
        };

        return button;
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