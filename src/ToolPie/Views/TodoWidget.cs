using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Services;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;

namespace ToolPie.Views;

/// <summary>待办面板：复用分组的卡片外观（描边/底/圆角/顶缘高光/右下角拖拽缩放）。
/// 内容区是待办列表 + 底部输入条：回车或点「添加」入列；勾选即完成并自动隐藏。
/// 数据直接写进 WidgetInstance.Todos，改动经 Changed 事件通知宿主落盘（不整树重绘）。
/// 已完成的条目不再显示，但记录保留在配置里。</summary>
public sealed class TodoWidget : UserControl, IWidgetView
{
    private readonly WidgetStyleConfig _s;
    private readonly string _theme;
    private readonly WidgetInstance _widget;
    private FrameworkElement _root = null!;
    private Border _grip = null!;   // 右下角拖拽手柄（hover 面板时才显示）
    private readonly StackPanel _list = new();
    private readonly TextBox _addBox = new() { PlaceholderText = "输入待办…" };

    private bool _dragActive;
    private bool _resizeActive;
    private Point _resizeStart;
    private double _resizeStartW, _resizeStartH;

    /// <summary>拖拽移动中：参数为相对本组件左上角的坐标。</summary>
    public event Action<IWidgetView, Point>? MoveDrag;
    public event Action<IWidgetView>? MoveEnd;

    /// <summary>组件空白处右键：由宿主弹出组件菜单。</summary>
    public event Action<IWidgetView, Point>? WidgetMenuRequested;

    /// <summary>点击 header 的设置按钮（待办面板不提供设置按钮，接口契约占位，永不触发）。</summary>
    event Action<IWidgetView>? IWidgetView.HeaderSettingsClicked
    {
        add { }
        remove { }
    }

    /// <summary>右下角拖拽调尺寸：参数为拖拽后的宽高（像素）。</summary>
    public event Action<IWidgetView, double, double>? ResizeDrag;
    public event Action<IWidgetView>? ResizeEnd;

    /// <summary>待办内容变化（新增/勾选）：宿主据此落盘。</summary>
    public event Action? Changed;

    public WidgetInstance Model => _widget;

    public TodoWidget(WidgetInstance widget, WindowConfig cfg, WidgetStyleConfig style)
    {
        _widget = widget;
        _s = style;
        _theme = cfg.Theme;
        Background = UiColor.Brush("#000000", 0);
        Content = BuildHost();
    }

    private UIElement BuildHost()
    {
        var light = UiColor.IsLight(_theme);
        var frameBorder = light
            ? UiColor.Brush("#2E3A48", Math.Min(Math.Max(_s.Frame.BorderOpacity, 0.15), 0.35))
            : UiColor.Brush(_s.Frame.BorderColor, _s.Frame.BorderOpacity);
        var frameBg = light
            ? UiColor.Brush("#FFFFFF", Math.Max(_s.Frame.BackgroundOpacity, 0.80))
            : UiColor.Brush(_s.Frame.Background, _s.Frame.BackgroundOpacity);

        var content = new Grid();
        var showHeader = _s.Header.Show && _s.Header.Height > 0;
        if (showHeader)
        {
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(10, _s.Header.Height)) });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = BuildHeader();
            Grid.SetRow(header, 0);
            content.Children.Add(header);
        }
        else
        {
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        var scroller = new ScrollViewer
        {
            Content = _list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(scroller, showHeader ? 1 : 0);
        content.Children.Add(scroller);

        var addRow = BuildAddRow();
        Grid.SetRow(addRow, showHeader ? 2 : 1);
        content.Children.Add(addRow);

        // 顶缘高光线：卡片顶部一条 1px 亮线（同分组，仅深色主题）
        var frameLayers = new Grid();
        frameLayers.Children.Add(content);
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
        _root = BuildOuter(frame);

        var host = new Grid();
        host.Children.Add(_root);
        _grip = BuildGrip();
        host.Children.Add(_grip);
        AttachHoverReveal(host);

        // 长按空白处 → 拖动移动整个面板；checkbox / 输入框 / 添加按钮不触发
        _root.PointerPressed += OnRootPressed;
        _root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnRootMoved), true);
        _root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnRootReleased), true);
        _root.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnRootCanceled), true);
        _root.RightTapped += OnRootRightTapped;

        Rebuild();
        return host;
    }

    /// <summary>分组 header：强调色块 + 标题 + 发丝分隔线（不提供设置按钮）。</summary>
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

        var light = UiColor.IsLight(_theme);

        var mark = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(2),
            Background = UiColor.Brush("#F59E0B", 0.9),   // 待办用琥珀强调，和分组蓝区分
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 9, 0),
        };
        Grid.SetColumn(mark, 0);
        header.Children.Add(mark);

        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(_widget.Title) ? "待办" : _widget.Title,
            FontSize = Math.Clamp(_s.Header.FontSize, 8, 40),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = 40,
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, light ? 0.88 : 0.92)),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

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

    private FrameworkElement BuildAddRow()
    {
        var row = new Grid { Margin = new Thickness(0, Math.Max(4, _s.Layout.CellSpacing), 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _addBox.FontSize = Math.Max(12, _s.Header.FontSize - 1);
        _addBox.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            Add();
            e.Handled = true;
        };
        Grid.SetColumn(_addBox, 0);
        row.Children.Add(_addBox);

        var btn = new Button
        {
            Content = "添加",
            Padding = new Thickness(10, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
        };
        btn.Click += (_, _) => Add();
        Grid.SetColumn(btn, 1);
        row.Children.Add(btn);
        return row;
    }

    private UIElement BuildRow(TodoEntry t)
    {
        var light = UiColor.IsLight(_theme);
        var fs = Math.Max(12, _s.Header.FontSize - 1);

        // 小号勾选框：15×15 圆角方块（系统 CheckBox 固定 20px 偏大 → 缩小一档）。
        // 右侧留 10px：拉开「勾选框 ↔ 内容」间距。
        var box = new Border
        {
            Width = 15,
            Height = 15,
            CornerRadius = new CornerRadius(4),
            Background = UiColor.Brush("#000000", 0),
            BorderBrush = new SolidColorBrush(UiColor.LabelText(_theme, 0.40)),
            BorderThickness = new Thickness(1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };

        // 文本可换行：条目再长（含序号开头的长文本）也只是行变高，勾选框始终撑在第一行，
        // 三位数标号或多行内容都不会错位。
        var text = new TextBlock
        {
            Text = t.Text,
            FontSize = fs,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(UiColor.LabelText(_theme, 0.9)),
        };

        var line = new Grid { VerticalAlignment = VerticalAlignment.Center };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(box, 0);
        Grid.SetColumn(text, 1);
        line.Children.Add(box);
        line.Children.Add(text);

        var rowBg = UiColor.Brush("#FFFFFF", light ? 0.05 : 0.04);
        var rowHover = UiColor.Brush("#FFFFFF", light ? 0.09 : 0.08);

        // 整行可点 = 完成，比只点那个小方块命中区大得多；悬停轻微提亮，描边同步高亮
        var btn = new Button
        {
            Content = line,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 0, 0, Math.Max(2, _s.Layout.CellSpacing)),
            Background = rowBg,
            BorderThickness = new Thickness(0),
            UseSystemFocusVisuals = false,
        };
        btn.Resources["ButtonBackground"] = rowBg;
        btn.Resources["ButtonBackgroundPointerOver"] = rowHover;
        btn.Resources["ButtonBackgroundPressed"] = rowHover;
        btn.Resources["ButtonBorderBrush"] = UiColor.Brush("#000000", 0);
        btn.Resources["ButtonBorderBrushPointerOver"] = UiColor.Brush("#000000", 0);
        btn.Resources["ButtonBorderBrushPressed"] = UiColor.Brush("#000000", 0);
        btn.PointerEntered += (_, _) => box.BorderBrush = new SolidColorBrush(UiColor.LabelText(_theme, 0.65));
        btn.PointerExited += (_, _) => box.BorderBrush = new SolidColorBrush(UiColor.LabelText(_theme, 0.40));
        btn.Click += (_, _) => Complete(t);
        return btn;
    }

    /// <summary>勾选即完成：标记后自动从列表隐藏（记录保留在配置里）。</summary>
    private void Complete(TodoEntry t)
    {
        t.Done = true;
        Changed?.Invoke();
        Rebuild();
    }

    private void Add()
    {
        var text = _addBox.Text?.Trim() ?? "";
        if (text.Length == 0) return;
        _widget.Todos.Add(new TodoEntry { Text = text, Done = false });
        _addBox.Text = "";
        Changed?.Invoke();
        Rebuild();
    }

    /// <summary>按数据重建待办列表：已完成项不显示；空列表给一句空态提示。</summary>
    private void Rebuild()
    {
        _list.Children.Clear();
        foreach (var t in _widget.Todos)
        {
            if (t.Done) continue;
            _list.Children.Add(BuildRow(t));
        }
        if (_list.Children.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "还没有待办，在下面输一条吧",
                FontSize = Math.Max(12, _s.Header.FontSize - 2),
                Opacity = 0.45,
                Margin = new Thickness(8, 10, 8, 10),
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    // ==================== 面板整体拖动 ====================

    private void OnRootPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) return;
        // 命中交互控件（checkbox / 输入框 / 添加按钮）不触发面板拖动
        var src = e.OriginalSource as DependencyObject;
        if (FindParent<ButtonBase>(src) != null || FindParent<TextBox>(src) != null) return;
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
            },
        };
        grip.PointerEntered += (_, _) =>
        {
            grip.Background = UiColor.Brush("#7FA3D9", 0.25);
            Native.Win32.SetCursor(Native.Win32.LoadCursor(IntPtr.Zero, Native.Win32.OCR_SIZENWSE));
        };
        grip.PointerExited += (_, _) =>
        {
            grip.Background = UiColor.Brush("#000000", 0);
            Native.Win32.SetCursor(Native.Win32.LoadCursor(IntPtr.Zero, 32512)); // IDC_ARROW
        };
        grip.PointerPressed += OnGripPressed;
        grip.PointerMoved += OnGripMoved;
        grip.PointerReleased += OnGripReleased;
        grip.PointerCanceled += OnGripReleased;
        grip.Opacity = 0;                 // 默认隐藏：鼠标悬停到面板上才浮现（见 AttachHoverReveal）
        grip.IsHitTestVisible = true;     // 常驻命中：仅用 Opacity 控制显示，隐藏时也能按住开拖
        return grip;
    }

    /// <summary>拖拽手柄：悬停面板时显示、真正离开才隐藏。
    /// WinUI 指针在父↔子元素间移动会反复触发 Enter/Exit，Exit 用坐标判断是否真的离开面板，
    /// 避免在列表/输入框间移动时闪烁。
    /// 手柄命中常驻（BuildGrip 里 IsHitTestVisible=true），这里只切 Opacity：指针微移导致的
    /// 瞬时 Exit 不会把它变成“不可点”，右下角永远能按下开拖。</summary>
    private void AttachHoverReveal(Grid host)
    {
        void SetVisible(bool visible)
        {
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

    /// <summary>柔光外圈：在实线边框外再套一层很淡的粗边（与分组一致）。</summary>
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

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
        => VisualTree.FindParent<T>(d);
}