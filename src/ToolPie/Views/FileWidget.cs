using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using ToolPie.Config;
using ToolPie.Services;
using Windows.Foundation;

namespace ToolPie.Views;

/// <summary>
/// 文件窗组件：把任意文件 / 文件夹钉到面板上。
/// 点按文件 = 系统默认程序打开；点按文件夹 = 直接在资源管理器里打开该目录。
/// 外观复用分组的卡片 / 瓷片样式（描边、底色、圆角、顶缘高光、右下角拖拽缩放、hover 高亮）。
/// 条目来自 WidgetInstance.Files，编辑走右侧设置弹窗（与设置窗口共用），不做组内拖拽排序。
/// </summary>
public sealed class FileWidget : UserControl, IWidgetView
{
    private readonly WidgetStyleConfig _s;
    private readonly string _theme;
    private readonly BehaviorConfig _behavior;
    private readonly WidgetInstance _widget;
    private readonly Action? _closeOverlay;
    private readonly Action? _onTileClick;   // 编辑模式：点击瓷片由宿主打开设置
    private readonly int _spanX = 1;
    private readonly int _spanY = 1;
    private readonly double _gridTileX, _gridTileY;
    private readonly Grid _grid = new();
    private FrameworkElement _root = null!;
    private Grid? _contentGrid;              // 内容区（header+格子）：内部格子自适应尺寸的分母来源
    private Button _settingsBtn = null!;     // header 设置按钮（hover 组件时才显示）
    private Border _grip = null!;            // 右下角拖拽手柄（hover 组件时才显示）

    private readonly SolidColorBrush _cellFlat, _cellFlatBorder, _cellHover, _cellHoverBorder;

    private bool _dragActive;
    private bool _resizeActive;
    private Point _resizeStart;
    private double _resizeStartW, _resizeStartH;

    // ---- IWidgetView 契约：拖动移动 / 右键菜单 / header 设置 / 尺寸拖拽由宿主统一处理 ----
    public event Action<IWidgetView, Point>? MoveDrag;
    public event Action<IWidgetView>? MoveEnd;
    public event Action<IWidgetView, Point>? WidgetMenuRequested;
    public event Action<IWidgetView>? HeaderSettingsClicked;
    public event Action<IWidgetView, double, double>? ResizeDrag;
    public event Action<IWidgetView>? ResizeEnd;

    /// <summary>文件 / 文件夹瓷片右键：参数为条目与指针位置。</summary>
    public event Action<FileWidget, FileEntry, Point>? FileItemMenuRequested;

    public WidgetInstance Model => _widget;

    public FileWidget(
        WidgetInstance widget,
        WindowConfig cfg,
        WidgetStyleConfig style,
        Action? closeOverlay,
        Action? onTileClick = null)
    {
        _widget = widget;
        _s = style;
        _theme = cfg.Theme;
        _behavior = cfg.Behavior;
        _closeOverlay = closeOverlay;
        _onTileClick = onTileClick;
        Background = UiColor.Brush("#000000", 0);

        // 单个组件大小以「格子数」表达：优先本组件 IconSpan，否则跟随全局配置
        (_spanX, _spanY) = _s.IconSpanFor(widget);
        var cols = Math.Max(1, widget.ColSpan / _spanX);
        var rows = Math.Max(1, widget.RowSpan / _spanY);

        var lightCells = UiColor.IsLight(_theme);
        _cellFlat = lightCells ? UiColor.Brush("#FFFFFF", 0.92) : UiColor.Brush(_s.Cell.Background, _s.Cell.BackgroundOpacity);
        _cellFlatBorder = lightCells ? UiColor.Brush("#9AA1AA", 0.30) : UiColor.Brush(_s.Cell.BorderColor, _s.Cell.BorderOpacity);
        _cellHover = lightCells ? UiColor.Brush("#FFFFFF", 1.00) : UiColor.Brush(_s.Hover.Background, _s.Hover.BackgroundOpacity);
        _cellHoverBorder = lightCells ? UiColor.Brush("#3B82F6", 1.00) : UiColor.Brush(_s.Hover.BorderColor, _s.Hover.BorderOpacity);

        _grid.ColumnSpacing = Math.Max(0, _s.Layout.CellSpacing);
        _grid.RowSpacing = Math.Max(0, _s.Layout.CellSpacing);
        var tileW = Math.Max(1, cfg.Canvas.CellSize * _spanX);
        var tileH = Math.Max(1, cfg.Canvas.CellSize * _spanY);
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
        var capacity = cols * rows;
        foreach (var entry in (widget.Files ?? new()).Take(capacity))
        {
            var cell = CreateTile(entry, cfg.Canvas.CellSize);
            Grid.SetColumn(cell, placed % cols);
            Grid.SetRow(cell, placed / cols);
            _grid.Children.Add(cell);
            placed++;
        }
        if (placed == 0)
        {
            // 空文件窗：占住内容区给一句引导，空白处直接可拖动/右键
            var empty = new TextBlock
            {
                Text = "在右键菜单「添加文件 / 文件夹…」放些文件或文件夹",
                FontSize = Math.Max(12, _s.Header.FontSize - 2),
                Opacity = 0.45,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(8, 10, 8, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            _grid.Children.Add(empty);
        }

        var light = UiColor.IsLight(_theme);
        var frameBorder = light ? UiColor.Brush("#2E3A48", Math.Min(Math.Max(_s.Frame.BorderOpacity, 0.15), 0.35))
            : UiColor.Brush(_s.Frame.BorderColor, _s.Frame.BorderOpacity);
        var frameBg = light ? UiColor.Brush("#FFFFFF", Math.Max(_s.Frame.BackgroundOpacity, 0.80))
            : UiColor.Brush(_s.Frame.Background, _s.Frame.BackgroundOpacity);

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

        // 顶缘高光线（同分组/待办，仅深色主题）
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

        var host = new Grid();
        host.Children.Add(_root);
        _grip = BuildGrip();
        host.Children.Add(_grip);
        AttachHoverReveal(host);
        _root.PointerPressed += OnRootPressed;
        _root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnRootMoved), true);
        _root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnRootReleased), true);
        _root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnRootCanceled), true);
        _root.RightTapped += OnRootRightTapped;

        Content = host;
    }

    /// <summary>内部瓷片尺寸：上限 = 天然格宽（网格边长 × 占格数），放不下时收缩，与分组一致。</summary>
    private void FitTilesToContent()
    {
        var cols = _grid.ColumnDefinitions.Count;
        var rows = _grid.RowDefinitions.Count;
        if (cols <= 0 || rows <= 0) return;

        var availW = _contentGrid?.ActualWidth ?? 0;
        var availH = _contentGrid?.ActualHeight ?? 0;
        if (_s.Header.Show && _s.Header.Height > 0) availH = Math.Max(0, availH - Math.Max(10, _s.Header.Height));
        if (availW < 4 || availH < 4) return;

        var gap = Math.Max(0, _s.Layout.CellSpacing);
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
            Log.Info($"[widget] file tiles fit content: {cols}x{rows} cell={colW:0.#}x{rowH:0.#} avail={availW:0.}x{availH:0.}");
    }

    /// <summary>文件窗 header：文件强调色（青绿）+ 标题 + 设置按钮（hover 显示）。</summary>
    private FrameworkElement BuildHeader()
    {
        var header = new Grid { Height = Math.Max(10, _s.Header.Height), HorizontalAlignment = HorizontalAlignment.Stretch };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleSize = Math.Clamp(_s.Header.FontSize, 8, 40);
        var light = UiColor.IsLight(_theme);

        var mark = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(2),
            Background = UiColor.Brush("#10B981", 0.9),   // 文件窗用青绿强调，和分组蓝 / 待办琥珀区分
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 9, 0),
        };
        Grid.SetColumn(mark, 0);
        header.Children.Add(mark);

        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_widget.Title) ? "文件窗" : _widget.Title,
            FontSize = titleSize,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = 40,
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, light ? 0.88 : 0.92)),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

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
        settingsBtn.RightTapped += (_, _) => WidgetMenuRequested?.Invoke(this, new Point(0, 0));
        _settingsBtn = settingsBtn;
        _settingsBtn.Opacity = 0;
        _settingsBtn.IsHitTestVisible = false;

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

    /// <summary>文件 / 文件夹瓷片：图标 + 名称；点按打开（编辑预览模式则由宿主打开设置）。</summary>
    private FrameworkElement CreateTile(FileEntry entry, double cellSize)
    {
        var showLabel = _s.Cell.ShowLabel;
        var ratio = Math.Clamp(_s.Cell.LabelHeightRatio, 0.05, 0.45);
        var fontRatio = Math.Clamp(_s.Cell.LabelFontRatio, 0.20, 0.90);
        var approxH = cellSize * _spanY;
        var labelHeight = showLabel ? approxH * ratio : 0;

        var name = DisplayName(entry);
        var light = UiColor.IsLight(_theme);
        var flat = _cellFlat;
        var flatBorder = _cellFlatBorder;
        var hover = _cellHover;
        var hoverBorder = _cellHoverBorder;

        var initialSide = Math.Max(8, approxH - labelHeight);
        var iconBox = new Grid
        {
            Width = initialSide,
            Height = initialSide,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        LoadTileIcon(iconBox, entry);

        var content = new Grid();
        TextBlock? nameText = null;
        RowDefinition? labelRow = null;
        if (showLabel)
        {
            labelRow = new RowDefinition { Height = new GridLength(labelHeight) };
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(labelRow);

            nameText = new TextBlock
            {
                Text = name,
                FontSize = Math.Clamp(labelHeight * fontRatio, 8, 400),
                LineHeight = labelHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                CharacterSpacing = 40,
                Opacity = 0.9,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UiColor.Brush(light ? "#1A1D21" : "#FFFFFF", 0.9),
            };
            Grid.SetRow(iconBox, 0);
            Grid.SetRow(nameText, 1);
            content.Children.Add(iconBox);
            content.Children.Add(nameText);
        }
        else
        {
            content.Children.Add(iconBox);
        }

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
            Tag = entry,
        };

        void ApplyTileSize()
        {
            var bw = button.ActualWidth - 4;
            var bh = button.ActualHeight - 4;
            if (bw < 4 || bh < 4) return;

            var lh = showLabel ? Math.Min(bh * ratio, bh * 0.4) : 0;
            if (labelRow != null) labelRow.Height = new GridLength(lh);
            if (nameText != null)
            {
                nameText.FontSize = Math.Clamp(lh * fontRatio, 8, 400);
                nameText.LineHeight = lh;
            }

            var availH = Math.Max(0, bh - lh);
            var side = Math.Min(bw, availH) * 0.88;
            if (side < 4) return;
            iconBox.Width = side;
            iconBox.Height = side;
        }
        button.SizeChanged += (_, _) => ApplyTileSize();
        button.Loaded += (_, _) => ApplyTileSize();

        if (_s.Cell.HoverTooltip)
            ToolTipService.SetToolTip(button, entry.Path);

        button.Resources["ButtonBackground"] = flat;
        button.Resources["ButtonBackgroundPointerOver"] = hover;
        button.Resources["ButtonBorderBrush"] = flatBorder;
        button.Resources["ButtonBorderBrushPointerOver"] = hoverBorder;

        button.PointerEntered += (_, _) =>
        {
            button.Background = hover;
            button.BorderBrush = hoverBorder;
        };
        button.PointerExited += (_, _) =>
        {
            button.Background = flat;
            button.BorderBrush = flatBorder;
        };

        button.Click += (_, _) =>
        {
            if (_onTileClick != null) _onTileClick();           // 编辑模式：打开文件窗设置
            else Launch(entry);                                 // 正常模式：打开文件 / 文件夹
        };
        return button;
    }

    /// <summary>点按打开：文件走系统默认程序、文件夹在资源管理器打开；按配置决定是否随后关面板。</summary>
    private void Launch(FileEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Path)) return;
        Log.Info($"file widget open: '{(Directory.Exists(entry.Path) ? "folder" : "file")}' {entry.Path}");
        AppLauncher.LaunchPath(entry.Path, _behavior.CloseAfterLaunch ? _closeOverlay : null);
    }

    /// <summary>瓷片图标：盘上缓存 → 同步解码；缺失走 文件夹/文件 图形占位 + 后台提取补齐。</summary>
    private void LoadTileIcon(Grid iconBox, FileEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Path)) { ShowPlaceholder(iconBox, entry); return; }

        var source = IconService.GetCachedBitmap(entry.Path);
        if (source != null)
        {
            var img = new Image { Stretch = Stretch.Uniform, Source = source };
            img.ImageFailed += (_, _) =>
            {
                IconService.InvalidateCache(entry.Path);
                ShowPlaceholder(iconBox, entry);
                LoadIconLate(iconBox, entry, 0);
            };
            iconBox.Children.Add(img);
            return;
        }

        ShowPlaceholder(iconBox, entry);
        LoadIconLate(iconBox, entry, 0);
    }

    /// <summary>占位图形：文件夹 = 青绿文件夹符号，文件 = 淡蓝文档符号。</summary>
    private void ShowPlaceholder(Grid iconBox, FileEntry entry)
    {
        iconBox.Children.Clear();
        var isDir = !string.IsNullOrEmpty(entry.Path) && Directory.Exists(entry.Path);
        iconBox.Children.Add(new SymbolIcon
        {
            Symbol = isDir ? Symbol.Folder : Symbol.OpenFile,
            Width = 48,
            Height = 48,
            Foreground = UiColor.Brush(isDir ? "#10B981" : "#8FA3C4", 0.95),
        });
    }

    /// <summary>后台提取图标（非 UI 线程），完成后回 UI 线程换图；失败延时重试一次，再失败保留占位。</summary>
    private async void LoadIconLate(Grid iconBox, FileEntry entry, int attempt)
    {
        var dq = DispatcherQueue;
        string? file = null;
        try
        {
            file = await Task.Run(() => IconService.GetCachedIconPath(entry.Path));
            if (file == null && attempt == 0)
            {
                IconService.InvalidateCache(entry.Path);
                await Task.Delay(1500);
                file = await Task.Run(() => IconService.GetCachedIconPath(entry.Path));
            }
            if (file == null) return;
        }
        catch (Exception ex)
        {
            Log.Warn($"file widget icon late-load failed: {ex.Message}");
            return;
        }

        dq?.TryEnqueue(() =>
        {
            if (iconBox == null) return;
            try
            {
                var bmp = new BitmapImage(new Uri(file));
                var img = new Image { Stretch = Stretch.Uniform, Source = bmp };
                img.ImageFailed += (_, _) => ShowPlaceholder(iconBox, entry);
                iconBox.Children.Clear();
                iconBox.Children.Add(img);
                Log.Info($"file widget icon swap: '{entry.Path}'");
            }
            catch (Exception ex)
            {
                Log.Warn($"file widget icon swap failed: {ex.Message}");
                ShowPlaceholder(iconBox, entry);
            }
        });
    }

    /// <summary>显示名：留空时取路径的文件名 / 文件夹名；根路径（如 C:\）直接显示路径本身。</summary>
    private static string DisplayName(FileEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Name)) return entry.Name.Trim();
        var path = entry.Path ?? "";
        var trimmed = path.TrimEnd('\\', '/');
        var name = System.IO.Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    // ==================== 组件整体拖动 ====================

    private void OnRootPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        // 按在瓷片按钮上：交给按钮自己的点击手势，不进入组件拖动
        if (VisualTree.FindParent<ButtonBase>(e.OriginalSource as DependencyObject) != null) return;
        _dragActive = true;
        _root.CapturePointer(e.Pointer);
    }

    private void OnRootMoved(object sender, PointerRoutedEventArgs e)
    {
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

    private void OnRootCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragActive) return;
        _dragActive = false;
        _root.ReleasePointerCaptures();
        MoveEnd?.Invoke(this);
    }

    private void OnRootRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        // 瓷片上的右键交给它自己的处理器（见 CreateTile 宿主菜单挂钩）
        if (VisualTree.FindParent<Button>(e.OriginalSource as DependencyObject) is Button tile && tile.Tag is FileEntry entry)
        {
            FileItemMenuRequested?.Invoke(this, entry, e.GetPosition(this));
            e.Handled = true;
            return;
        }
        WidgetMenuRequested?.Invoke(this, e.GetPosition(this));
        e.Handled = true;
    }

    // ==================== 右下角拖拽调尺寸 ====================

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
                IsHitTestVisible = false,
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

    // ==================== hover 装饰 ====================

    /// <summary>设置按钮与拖拽手柄：悬停组件时显示、真正离开才隐藏（坐标判界，同分组实现）。</summary>
    private void AttachHoverReveal(Grid host)
    {
        void SetVisible(bool visible)
        {
            _settingsBtn.Opacity = visible ? 1 : 0;
            _settingsBtn.IsHitTestVisible = visible;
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

    /// <summary>柔光外圈（与分组 / 待办一致）。</summary>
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