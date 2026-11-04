using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace ToolPie.Views;

/// <summary>普通设置窗口：布局可视化编辑 / 参数设置，右侧常驻与 overlay 同构的实时预览。</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly ConfigService _cfg;
    private readonly CanvasHost _preview;
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6, 12, 10) };
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;

    private readonly UIElement _layoutPage;
    private readonly List<SettingsSection> _settingsSections;
    private ContentControl _contentHost = null!;
    private StackPanel _navStack = null!;
    private Grid _body = null!;
    private ColumnDefinition _contentCol = null!;
    private Grid _screenFill = null!;
    private Border _screenBox = null!;
    private CompositeTransform _previewTransform = null!;
    private TextBlock _zoomText = null!;
    private double _previewZoom = 1.0;
    private bool _previewFit = true; // 当前处于「全貌视角」（打开默认/Ctrl+0）：视口变化仅保持居中、不重算缩放；手动缩放/拖动后退出
    private bool _fitOnceApplied;    // 首次真实布局尺寸就绪时已取过一次全貌
    private TextBlock _previewDiag = null!; // 只读诊断：fit 计算结果与视口/变换数值，排障用
    private int _overlayWidth = 2560;
    private int _overlayHeight = 1440;
    private bool _splitDragging;
    private double _splitStartX;
    private double _splitStartWidth;
    private bool _ratioApplied;
    private bool _panDragging;
    private Windows.Foundation.Point _panStart;
    private double _panStartTx;
    private double _panStartTy;

    private const double NavWidth = 190;
    private const double SplitWidth = 6;
    private const double ContentMin = 340;
    private const double PreviewMin = 300;

    public event Action? ConfigSaved;
    public event Action? ConfigDismissed;

    public SettingsWindow(ConfigService cfg)
    {
        _cfg = cfg;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        Title = "ToolPie 设置";
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        _hwnd = WindowNative.GetWindowHandle(this);

        UiStateStore.Load();
        LoadScreenSize();

        // 预览与 overlay 共用同一渲染组件：同列数格子等比缩小，点击 / 拖放走编辑模式
        _preview = new CanvasHost(
            _cfg.Window, _cfg.Apps, _cfg.Canvas.Widgets,
            persist: null, editMode: true,
            widgetClicked: w => { RebuildNav(w.Id); OpenWidgetEditor(w); },
            backgroundFloor: 0.5);
        _preview.Edited += () => SetStatus("布局已改动（尚未保存）");
        _preview.StatusNotified += msg => SetStatus(msg);
        // 预览的 overlay 与真实屏幕同尺寸：CanvasHost 按同样像素布局，所见即所得
        _preview.Width = _overlayWidth;
        _preview.Height = _overlayHeight;

        // 页面只构建一次，切换菜单时换 Content，保留各自的编辑状态
        _layoutPage = BuildLayoutTab();
        _settingsSections = BuildSettingsSections();

        // 内容必须填满面板宽度（ContentControl 默认 Left 对齐会让 ScrollViewer 收缩到内容宽度，
        // 滚动条跟着贴在内容右缘而不是面板右缘），改 Stretch 后滚动条贴到面板最右侧
        _contentHost = new ContentControl
        {
            Content = _layoutPage,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };

        // ============ 左侧导航：按「默认入口 / 程序框 / 设置分组」聚合 ============
        _navStack = new StackPanel { Spacing = 2 };
        RebuildNav(null);
        // 导航列表再嵌一层内衬：比卡片暗一档、加细描边，滚动条贴内衬右缘，层级更清楚
        var navScroll = new ScrollViewer
        {
            Content = _navStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 14, 0), // 右侧空出滚动条专属位置
        };
        // 左侧导航底部固定一行版本号（x.y.z-githash），一眼确认 build
        var navColumn = new Grid();
        navColumn.RowDefinitions.Add(new RowDefinition());
        navColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var versionText = new TextBlock
        {
            Text = $"v{BuildInfo.Version}-{BuildInfo.Commit}",
            FontSize = 10,
            Opacity = 0.5,
            Margin = new Thickness(8, 8, 0, 2),
        };
        Grid.SetRow(navScroll, 0);
        Grid.SetRow(versionText, 1);
        navColumn.Children.Add(navScroll);
        navColumn.Children.Add(versionText);
        var navInner = new Border
        {
            Child = navColumn,
            Background = VerticalGrad("#252525", "#1F1F1F"),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(50, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 4, 0, 4),
        };
        var navCard = new Border
        {
            Child = navInner,
            Background = VerticalGrad("#343434", "#262626"),
            BorderBrush = VerticalGrad("#4C4C4C", "#2B2B2B"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 11, 14),
            Padding = new Thickness(6, 8, 6, 8),
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        // ============ 中间内容 ============
        // 设置内容同样嵌一层内衬：比卡片暗一档、加细描边，滚动条贴内衬右缘而不是卡片外缘
        var contentInner = new Border
        {
            Child = _contentHost,
            Background = VerticalGrad("#252525", "#1F1F1F"),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(50, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
        };
        var contentCard = new Border
        {
            Child = contentInner,
            Background = VerticalGrad("#313131", "#242424"),
            BorderBrush = VerticalGrad("#4A4A4A", "#2A2A2A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 14),
            Padding = new Thickness(12),
            MinWidth = ContentMin,
        };

        // ============ 可拖分栏：拖动改变内容列宽度，释放后记住比例 ============
        var splitter = new SplitterBar
        {
            Width = SplitWidth,
            Background = UiColor.Brush("#000000", 0),
            Margin = new Thickness(0, 0, 0, 14),
        };
        splitter.PointerPressed += OnSplitPressed;
        splitter.PointerMoved += OnSplitMoved;
        splitter.PointerReleased += OnSplitReleased;
        splitter.PointerCaptureLost += OnSplitReleased;

        // ============ 右侧预览：真实屏幕大小的 overlay + 视口 ============
        var previewCard = new Border
        {
            Background = VerticalGrad("#313131", "#242424"),
            BorderBrush = VerticalGrad("#4A4A4A", "#2A2A2A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 14, 14),
            Padding = new Thickness(10),
            MinWidth = PreviewMin,
        };

        var previewHead = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 2, 10) };
        _zoomText = new TextBlock
        {
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        UpdateZoomLabel();
        previewHead.Children.Add(_zoomText);
        var addBtn = new Button
        {
            Content = "＋ 新建程序框",
            Margin = new Thickness(10, 0, 0, 0),
            Padding = new Thickness(10, 4, 10, 4),
        };
        addBtn.Click += (_, _) =>
        {
            var w = _preview.AddWidget();
            RebuildNav(w.Id);
            SetStatus($"已新建程序框「{w.Id}」，记得保存");
        };
        previewHead.Children.Add(addBtn);

        // 视口：深色底 + 裁剪（overlay 真实尺寸，远大于视口，溢出部分不可见）
        _screenFill = new Grid
        {
            Background = UiColor.Brush("#0B0B0B", 1),
            BorderBrush = UiColor.Brush("#3A3A3A", 1),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Clip = new RectangleGeometry(),
        };
        // overlay：1:1 像素，与真实屏幕同尺寸；变换（缩放+平移）完全由视口控制
        _screenBox = new Border
        {
            Background = UiColor.Brush("#000000", 1),
            CornerRadius = new CornerRadius(4),
            Child = _preview,
            Width = _overlayWidth,
            Height = _overlayHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _previewTransform = new CompositeTransform();
        _screenBox.RenderTransform = _previewTransform;
        _screenFill.PointerWheelChanged += OnPreviewWheel;
        _screenFill.PointerPressed += OnPreviewPressed;
        _screenFill.PointerMoved += OnPreviewMoved;
        _screenFill.PointerReleased += OnPreviewReleased;
        _screenFill.PointerCanceled += OnPreviewReleased;
        _screenFill.PointerCaptureLost += OnPreviewReleased;
        _screenFill.DoubleTapped += OnPreviewResetTap;
        _screenFill.SizeChanged += OnPreviewViewportChanged;

        _screenFill.Children.Add(_screenBox);

        var previewHint = new TextBlock
        {
            Text = "Ctrl+滚轮放大看 1:1 细节 · Ctrl+左键拖动画布 · Ctrl+0 还原全貌；拖 exe/快捷方式到程序框装入，点程序框编辑，长按图标排序。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.55,
            Margin = new Thickness(2, 8, 2, 0),
        };
        var previewColumn = new Grid();
        previewColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewColumn.RowDefinitions.Add(new RowDefinition());
        previewColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // 只读诊断：预览卡底部独立一行（视口外，不遮挡 overlay、不与提示文字重叠）
        _previewDiag = new TextBlock
        {
            FontSize = 10,
            Opacity = 0.5,
            Margin = new Thickness(2, 2, 2, 0),
            MaxWidth = 430,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetRow(previewHead, 0);
        Grid.SetRow(_screenFill, 1);
        Grid.SetRow(previewHint, 2);
        Grid.SetRow(_previewDiag, 3);
        previewColumn.Children.Add(previewHead);
        previewColumn.Children.Add(_screenFill);
        previewColumn.Children.Add(previewHint);
        previewColumn.Children.Add(_previewDiag);
        previewCard.Child = previewColumn;

        // ============ 顶栏布局 ============
        _body = new Grid();
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NavWidth) });            // 0 左侧导航
        _contentCol = new ColumnDefinition { Width = new GridLength(480) };                                // 1 内容区（分栏控制）
        _body.ColumnDefinitions.Add(_contentCol);
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SplitWidth) });          // 2 拖动条
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 3 预览
        // 每张卡片垫一片错位投影，从最深背景中“浮”起来
        var navHost = LiftCard(navCard);
        var contentHost = LiftCard(contentCard);
        var previewHost = LiftCard(previewCard);
        Grid.SetColumn(navHost, 0);
        Grid.SetColumn(contentHost, 1);
        Grid.SetColumn(splitter, 2);
        Grid.SetColumn(previewHost, 3);
        _body.Children.Add(navHost);
        _body.Children.Add(contentHost);
        _body.Children.Add(splitter);
        _body.Children.Add(previewHost);

        var header = new Grid { Margin = new Thickness(14, 12, 14, 10) };
        var hint = new TextBlock
        {
            Text = "改动保存后立即生效：下次唤出时会刷新；面板正在显示时也会即时重绘。",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
        };
        header.Children.Add(hint);

        // ============ 底部操作栏 ============
        var cancel = new Button { Content = "取消" };
        var save = new Button
        {
            Content = "保存",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        cancel.Click += (_, _) => CancelAll();
        save.Click += (_, _) => SaveAll();

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);

        var openJson = new Button { Content = "打开 JSON", Margin = new Thickness(0, 0, 14, 0) };
        openJson.Click += (_, _) => OpenJsonFile();

        var footerBar = new Grid();
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(openJson, 0);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(actions, 2);
        footerBar.Children.Add(openJson);
        footerBar.Children.Add(_status);
        footerBar.Children.Add(actions);

        var footer = new Border
        {
            Child = footerBar,
            Background = VerticalGrad("#323232", "#242424"),
            BorderBrush = VerticalGrad("#4A4A4A", "#2E2E2E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 14, 14),
            Padding = new Thickness(14, 8, 14, 8),
        };

        // 窗口最底层最深，卡片以渐变 + 投影浮起，形成层级
        var root = new Grid { Background = VerticalGrad("#232323", "#161616") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(header, 0);
        Grid.SetRow(_body, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(header);
        root.Children.Add(_body);
        root.Children.Add(footer);

        // Ctrl+0：还原预览缩放与平移位置到中心；Ctrl 键状态同步预览交互锁定
        // 不用 KeyboardAccelerator（会自动弹悬停 tooltip “Ctrl+0”），改由按键处理
        root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Control) SyncPanLock();
            else if (e.Key == Windows.System.VirtualKey.Number0 && IsDown(Windows.System.VirtualKey.Control)) ResetPreviewView();
        };
        root.KeyUp += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Control) SyncPanLock();
        };

        root.Loaded += (_, _) =>
        {
            ApplySplitRatio(UiStateStore.SplitRatio);
            // 兜底：布局一帧后强制把 overlay 摆到中心（等比全貌），避免 SizeChanged 时序导致停在左上角
            DispatcherQueue.TryEnqueue(() => ResetPreviewView());
            // 再校验一帧：Reset 若因视口尺寸未就绪误用兜底尺寸，守卫会用真实视口修正
            DispatcherQueue.TryEnqueue(EnsureOverview);
        };
        _body.SizeChanged += (_, _) =>
        {
            if (_body.ActualWidth <= 0) return;
            if (!_ratioApplied)
            {
                _ratioApplied = true;
                ApplySplitRatio(UiStateStore.SplitRatio);
            }
            // 首次真实布局尺寸就绪：默认处于全貌跟随（缩放/拖动过则是 false），
            // 此刻强制取一次全貌，补上 _screenFill 尺寸事件早于布局、fit 始终未执行的路径
            if (_previewFit && !_fitOnceApplied && _screenFill.ActualWidth > 0)
            {
                _fitOnceApplied = true;
                ResetPreviewView();
            }
        };

        Content = root;
        AppWindow.Resize(new SizeInt32(1420, 820));
        Activate();
    }

    // ==================== 左侧导航 ====================

    /// <summary>重建左侧菜单：默认入口 + 每个程序框 + 各设置分组。<paramref name="selectWidgetId"/>
    /// 为 null 时选中「布局操作」，否则选中对应程序框项。</summary>
    private void RebuildNav(string? selectWidgetId)
    {
        _navStack.Children.Clear();

        _navStack.Children.Add(NavGroup("布局"));
        var layoutItem = NavItem("布局操作", _layoutPage);
        layoutItem.IsChecked = selectWidgetId == null;
        _navStack.Children.Add(layoutItem);

        foreach (var w in _cfg.Canvas.Widgets.ToList())
        {
            var item = NavItem($"{w.Id} · {w.ColSpan}×{w.RowSpan}", BuildWidgetPage(w));
            item.IsChecked = selectWidgetId == w.Id;
            _navStack.Children.Add(item);
        }

        _navStack.Children.Add(NavGroup("设置"));
        foreach (var s in _settingsSections)
            _navStack.Children.Add(NavItem(s.Title, s.Page));
    }

    private static TextBlock NavGroup(string text)
        => new() { Text = text, Opacity = 0.55, FontSize = 12, Margin = new Thickness(10, 12, 0, 2) };

    private RadioButton NavItem(string title, UIElement page)
    {
        var rb = new RadioButton
        {
            Content = title,
            GroupName = "settingsNav",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(4, 0, 4, 0),
        };
        rb.Checked += (_, _) => _contentHost.Content = page;
        return rb;
    }

    /// <summary>某个程序框的配置面板：信息 + 编辑 + 删除。</summary>
    private UIElement BuildWidgetPage(WidgetInstance widget)
    {
        var sp = new StackPanel { Spacing = 14, Margin = new Thickness(6, 4, 6, 4) };
        sp.Children.Add(new TextBlock
        {
            Text = $"程序框 {widget.Id}",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 16,
        });

        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
        };
        var tips = new StackPanel { Spacing = 8 };
        var capacity = LayoutValidator.Capacity(widget, _cfg.Window.Widget);
        tips.Children.Add(new TextBlock { Text = "尺寸 " + widget.ColSpan + "×" + widget.RowSpan + " 格", Opacity = 0.8 });
        tips.Children.Add(new TextBlock { Text = $"已放 {widget.Apps.Count} 个应用（容量 {capacity}）", Opacity = 0.8 });
        tips.Children.Add(new TextBlock
        {
            Text = "· 右侧预览里拖动本框可换位，长按框内图标可排序",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 想调整应用网格大小（占 2×2 格）可在「设置 → 程序外观」改 cellSpan",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        card.Child = tips;
        sp.Children.Add(card);

        var edit = new Button { Content = "编辑应用列表" };
        edit.Click += (_, _) => OpenWidgetEditor(widget);
        var del = new Button { Content = "删除此程序框", Margin = new Thickness(8, 0, 0, 0) };
        del.Click += async (_, _) =>
        {
            var confirm = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = $"删除程序框「{widget.Id}」？",
                Content = $"该框下的 {widget.Apps.Count} 个应用将一并从布局移除（应用库本身不删除）。",
                PrimaryButtonText = "删除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close,
            };
            if (await confirm.ShowAsync() == ContentDialogResult.Primary)
            {
                _preview.RemoveWidget(widget);
                _contentHost.Content = _layoutPage;
                RebuildNav(null);
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(edit);
        row.Children.Add(del);
        sp.Children.Add(row);
        return sp;
    }

    // ==================== 分栏拖动 ====================

    private void OnSplitPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(_body).Properties.IsLeftButtonPressed) return;
        _splitDragging = true;
        _splitStartX = e.GetCurrentPoint(_body).Position.X;
        _splitStartWidth = _contentCol.Width.Value;
        ((UIElement)sender).CapturePointer(e.Pointer);
    }

    private void OnSplitMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_splitDragging) return;
        var delta = e.GetCurrentPoint(_body).Position.X - _splitStartX;
        ApplyContentWidth(_splitStartWidth + delta);
    }

    private void OnSplitReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_splitDragging) return;
        _splitDragging = false;
        var release = (UIElement)sender;
        release.ReleasePointerCapture(e.Pointer);
        SaveSplitRatio();
    }

    /// <summary>把内容列设为像素宽度，并夹在上下限之间。</summary>
    private void ApplyContentWidth(double px)
    {
        if (_body.ActualWidth <= 0) return;
        var avail = _body.ActualWidth - NavWidth - SplitWidth;
        px = Math.Clamp(px, ContentMin, avail - PreviewMin);
        _contentCol.Width = new GridLength(Math.Max(ContentMin, px));
    }

    /// <summary>按记忆比例恢复分栏（avail 可能随窗口变化）。</summary>
    private void ApplySplitRatio(double ratio)
    {
        if (_body.ActualWidth <= 0) return;
        var avail = _body.ActualWidth - NavWidth - SplitWidth;
        ApplyContentWidth(avail * ratio);
    }

    private void SaveSplitRatio()
    {
        var content = _contentCol.Width.Value;
        var preview = Math.Max(1, _body.ActualWidth - NavWidth - SplitWidth - content);
        UiStateStore.SplitRatio = content / (content + preview);
        UiStateStore.Save();
    }

    // ==================== 预览视口：真实屏幕大小的 overlay ====================

    private void LoadScreenSize()
    {
        try
        {
            // 与真实 overlay 同源：Win32 物理像素工作区/整屏（按 BoundsSource 对齐）。
            // 之前用 DisplayArea.WorkArea 拿到的是 DIP 逻辑尺寸，高 DPI 屏（如 2540×1440@133%）
            // 会缩成 1920×1048，预览按它排网格就把真实布局里超出的格子丢掉 → 「部分 overlay」。
            var rect = OverlayWindow.GetMonitorRect(_hwnd, _cfg.Window.Canvas.BoundsSource == "workArea");
            if (rect.Width > 0 && rect.Height > 0)
            {
                _overlayWidth = rect.Width;
                _overlayHeight = rect.Height;
            }
        }
        catch
        {
            // 获取失败时保持默认 2560×1440
        }
    }

    /// <summary>视口尺寸变化：更新裁剪矩形；overlay 尺寸永远固定（真实屏幕像素 1:1）。
    /// 处于「全貌跟随」状态时无视口如何变，都重新把整个 overlay 完整放进视口——视口里始终是完整的它；
    /// 一旦滚轮缩放 / 拖动过就退出跟随，之后 resize 完全不再打扰当前取景。</summary>
    private void OnPreviewViewportChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width;
        var h = e.NewSize.Height;
        if (w <= 0 || h <= 0) return;

        if (_screenFill.Clip is RectangleGeometry rg)
            rg.Rect = new Windows.Foundation.Rect(0, 0, w, h);

        // 全貌视角下：优先保证 overlay 完整收进视口。
        // 第一条真实视口尺寸一旦可用，就强制用真实尺寸取一次全貌——Loaded 前兜底 fit
        // 可能拿的是假视口（800×600），scale 从此错到位再无机会修正；此分支幂等，谁先
        // 到达真实尺寸谁设 _fitOnceApplied。之后视口再变走 EnsureOverview（只居中/越界修正）。
        if (!_previewFit) return;
        if (!_fitOnceApplied && _screenFill.ActualWidth > 0)
        {
            _fitOnceApplied = true;
            ResetPreviewView();
            return;
        }
        EnsureOverview();
    }

    /// <summary>全貌守卫（不依赖事件时序）：处于全貌视角时，若 overlay 的视觉尺寸超出视口
    /// （fit 之前漏算/算错都会留下 1:1 局部），就用当前真实视口尺寸重算等比全貌并居中；
    /// 已完整收进则仅保持居中。任何时刻“打开必见完整 overlay”由这里兜底。</summary>
    private void EnsureOverview()
    {
        if (_previewTransform == null || !_previewFit) return;
        var fillW = _screenFill.ActualWidth <= 0 ? 800 : _screenFill.ActualWidth;
        var fillH = _screenFill.ActualHeight <= 0 ? 600 : _screenFill.ActualHeight;
        var viewW = _overlayWidth * _previewTransform.ScaleX;
        var viewH = _overlayHeight * _previewTransform.ScaleY;
        if (viewW > fillW * 1.02 || viewH > fillH * 1.02)
        {
            _previewZoom = FitZoom();
            _previewTransform.ScaleX = _previewZoom;
            _previewTransform.ScaleY = _previewZoom;
        }
        CenterOverlay();
        UpdateZoomLabel();
    }

    // ==================== 预览缩放与平移 ====================

    /// <summary>Ctrl 状态 → 预览交互锁：程序框让位，保证 Ctrl+左键平移不被框内交互抢走。</summary>
    private void SyncPanLock()
        => _preview.SetInteractionLocked(IsDown(Windows.System.VirtualKey.Control));

    private void OnPreviewWheel(object sender, PointerRoutedEventArgs e)
    {
        SyncPanLock();
        // 只有按住 Ctrl 才接管滚轮，否则不打断其他操作
        if (!IsDown(Windows.System.VirtualKey.Control)) return;
        var pt = e.GetCurrentPoint(_screenFill).Position;
        var delta = e.GetCurrentPoint(_screenFill).Properties.MouseWheelDelta;
        SetPreviewZoom(_previewZoom * Math.Pow(1.2, delta / 120.0), pt);
        _previewFit = false;
        e.Handled = true;
    }

    private void OnPreviewPressed(object sender, PointerRoutedEventArgs e)
    {
        SyncPanLock();
        if (!IsDown(Windows.System.VirtualKey.Control)) return;
        if (!e.GetCurrentPoint(_screenFill).Properties.IsLeftButtonPressed) return;

        _panDragging = true;
        _panStart = e.GetCurrentPoint(_screenFill).Position;
        _panStartTx = _previewTransform.TranslateX;
        _panStartTy = _previewTransform.TranslateY;
        _screenFill.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnPreviewMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_panDragging) return;
        var cur = e.GetCurrentPoint(_screenFill).Position;
        _previewTransform.TranslateX = _panStartTx + (cur.X - _panStart.X);
        _previewTransform.TranslateY = _panStartTy + (cur.Y - _panStart.Y);
        _previewFit = false;
        e.Handled = true;
    }

    private void OnPreviewReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_panDragging) return;
        _panDragging = false;
        _screenFill.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    private void OnPreviewResetTap(object sender, DoubleTappedRoutedEventArgs e)
    {
        ResetPreviewView();
        e.Handled = true;
    }

    /// <summary>overlay 中心对准视口中心（保持当前缩放倍数）。</summary>
    private void CenterOverlay()
    {
        if (_previewTransform == null) return;
        var fillW = _screenFill.ActualWidth <= 0 ? 800 : _screenFill.ActualWidth;
        var fillH = _screenFill.ActualHeight <= 0 ? 600 : _screenFill.ActualHeight;
        _previewTransform.TranslateX = (fillW - _overlayWidth * _previewTransform.ScaleX) / 2;
        _previewTransform.TranslateY = (fillH - _overlayHeight * _previewTransform.ScaleY) / 2;
        UpdateZoomLabel();
    }

    /// <summary>整体还原：缩放回「全貌」（整个 overlay 收进视口，保持真实布局比例），并居中。
    /// 打开设置窗口的默认视角与 Ctrl+0 都是这个状态；Ctrl+滚轮放大即回到 1:1 细节。</summary>
    private void ResetPreviewView()
    {
        if (_previewTransform == null) return;
        _previewZoom = FitZoom();
        _previewTransform.ScaleX = _previewZoom;
        _previewTransform.ScaleY = _previewZoom;
        _previewFit = true;
        CenterOverlay();
    }

    /// <summary>「全貌」缩放倍数：整个 overlay（真实屏幕尺寸）收进当前视口并留 4% 边距。</summary>
    private double FitZoom()
    {
        var fillW = _screenFill.ActualWidth <= 0 ? 800 : _screenFill.ActualWidth;
        var fillH = _screenFill.ActualHeight <= 0 ? 600 : _screenFill.ActualHeight;
        // 全貌 = 整个 overlay（真实屏幕尺寸）收进当前视口的等比缩放，再留 4% 边距
        var fit = Math.Min(fillW / _overlayWidth, fillH / _overlayHeight) * 0.96;
        if (!double.IsFinite(fit) || fit <= 0) fit = 1;
        return fit;
    }

    

    /// <summary>以 <paramref name="anchor"/>（相对预览区的指针坐标）为锚点缩放：锚点下的内容保持不动。
    /// overlay 的布局位置是视口原点，变换直接用 Scale+Translate。</summary>
    private void SetPreviewZoom(double zoom, Windows.Foundation.Point anchor)
    {
        if (_previewTransform == null) return;

        var fillW = _screenFill.ActualWidth <= 0 ? 800 : _screenFill.ActualWidth;
        var fillH = _screenFill.ActualHeight <= 0 ? 600 : _screenFill.ActualHeight;
        // 最小缩放 = 刚好把整个 overlay 收进视口（再留一点），最大 8x 看细节
        var fit = Math.Min(fillW / _overlayWidth, fillH / _overlayHeight);
        var min = Math.Max(0.05, fit * 0.98);
        zoom = Math.Clamp(zoom, min, 8.0);
        if (Math.Abs(zoom - _previewZoom) < 0.001) return;

        var oldS = _previewTransform.ScaleX <= 0 ? 1 : _previewTransform.ScaleX;
        var localX = (anchor.X - _previewTransform.TranslateX) / oldS;
        var localY = (anchor.Y - _previewTransform.TranslateY) / oldS;

        _previewTransform.ScaleX = zoom;
        _previewTransform.ScaleY = zoom;
        _previewTransform.TranslateX = anchor.X - localX * zoom;
        _previewTransform.TranslateY = anchor.Y - localY * zoom;
        _previewZoom = zoom;

        UpdateZoomLabel();
    }

    private void UpdateZoomLabel()
    {
        if (_zoomText == null) return;
        var desc = Math.Abs(_previewZoom - 1) < 0.005
            ? "1:1 像素（与真实屏幕一致）  ·  Ctrl+滚轮缩放 · Ctrl+左键拖动 · Ctrl+0 还原全貌"
            : $"缩放 {_previewZoom:P0}  ·  Ctrl+滚轮调整 · Ctrl+0 还原全貌";
        _zoomText.Text = $"实时预览（{_overlayWidth}×{_overlayHeight}）  {desc}";
        // 只读诊断（不参与交互、单行不改变布局）：显示全貌比例/当前放大倍数/偏移/视口尺寸
        if (_previewDiag != null)
            _previewDiag.Text = $"overlay {_overlayWidth}×{_overlayHeight} · scale={_previewTransform.ScaleX:0.###} · 视觉={_overlayWidth * _previewTransform.ScaleX:0}×{_overlayHeight * _previewTransform.ScaleY:0}(=屏幕×scale) · 视口={_screenFill.ActualWidth:0}×{_screenFill.ActualHeight:0}";
    }

    // ==================== 层级样式 ====================

    /// <summary>从上到下的线性渐变画刷：顶部略亮（受光）、底部略暗（背光），比纯色更有体积感。</summary>
    private static LinearGradientBrush VerticalGrad(string top, string bottom)
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1),
        };
        b.GradientStops.Add(new GradientStop { Color = UiColor.Parse(top, 1), Offset = 0 });
        b.GradientStops.Add(new GradientStop { Color = UiColor.Parse(bottom, 1), Offset = 1 });
        return b;
    }

    /// <summary>给卡片垫一层错位半透明黑影：卡片压住阴影大片，只露出右/下 3px，
    /// 形成“卡片从深背景里浮起”的立体投影。投影层不参与点击命中。</summary>
    private static Grid LiftCard(Border card)
    {
        var host = new Grid();
        host.Children.Add(new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(100, 0, 0, 0)),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(2, 3, -3, -3),
            IsHitTestVisible = false,
        });
        host.Children.Add(card);
        return host;
    }

    // ==================== 公共操作 ====================

    /// <summary>点击预览中的程序框：弹出该框的编辑对话框（增删程序、提示尺寸）。</summary>
    private void OpenWidgetEditor(WidgetInstance widget)
    {
        try
        {
            var dlg = new WidgetEditorDialog(Content.XamlRoot, _hwnd, _uiQueue, _cfg.Apps, _cfg.Window.Widget, widget);
            dlg.Committed += () =>
            {
                _preview.Render();
                RebuildNav(widget.Id);
                SetStatus($"程序框「{widget.Id}」已更新（保存后生效）");
            };
            _ = dlg.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Write("open widget editor failed: " + ex);
            SetStatus("打开程序框编辑失败：" + ex.Message);
        }
    }

    /// <summary>右下角「保存」：设置页控件 + 应用库 + 画布布局全部写入单个 toolpie.json。</summary>
    private void SaveAll()
    {
        try
        {
            SaveWindowConfig();                                                     // 收集设置页控件 → 内存
            ConfigService.SaveAll(_cfg.Window, _cfg.Apps, _cfg.Canvas);             // 三合一落盘
            if (_preview.ActualWidth > 0) _preview.Render();                        // 深浅/外观改动即时反映到预览（overlay 本体走热加载）
            var issues = LayoutValidator.Validate(_cfg.Canvas.Widgets, _cfg.Window.Widget, _cfg.Apps);
            if (issues.Count == 0)
            {
                SetStatus("已全部保存到 toolpie.json（正在显示的面板即时刷新）");
            }
            else
            {
                Log.Write("layout check: " + string.Join("；", issues));
                SetStatus($"已保存，但有 {issues.Count} 处布局异常（详见弹窗）");
                _ = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = $"布局有 {issues.Count} 处异常",
                    Content = new ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = new TextBlock
                        {
                            Text = "· " + string.Join("\n· ", issues),
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                    CloseButtonText = "知道了",
                }.ShowAsync();
            }
            ConfigSaved?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write("save all failed: " + ex);
            SetStatus("保存失败：" + ex.Message);
        }
    }

    /// <summary>用系统默认编辑器打开配置文件（不存在则先落盘默认值）。</summary>
    private void OpenJsonFile()
    {
        try
        {
            if (!File.Exists(ConfigService.ConfigFile))
                ConfigService.SaveAll(_cfg.Window, _cfg.Apps, _cfg.Canvas);
            Process.Start(new ProcessStartInfo(ConfigService.ConfigFile) { UseShellExecute = true });
            SetStatus("已用默认程序打开 toolpie.json");
        }
        catch (Exception ex)
        {
            Log.Write("open json failed: " + ex.Message);
            SetStatus("打开 JSON 失败：" + ex.Message);
        }
    }

    /// <summary>右下角「取消」：放弃全部内存改动（从盘重读），确保再唤出的面板还是 json 里的样子。</summary>
    private void CancelAll()
    {
        _cfg.Reload();
        ConfigDismissed?.Invoke();
        Close();
    }

    private UIElement BuildLayoutTab()
    {
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(6, 4, 6, 4) };

        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
        };
        var tips = new StackPanel { Spacing = 8 };
        tips.Children.Add(new TextBlock
        {
            Text = "布局操作",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 15,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 右侧是真实屏幕大小的 overlay 实时预览：视口只见一部分（正常），Ctrl+滚轮缩放看全貌，Ctrl+左键拖动查看任意位置",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 把 exe 或快捷方式直接拖到某个程序框上，即可装入该框",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 点击程序框或左侧「程序框 wxxxx」可编辑该框：增删应用、删除程序框",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 拖动中间分隔条可调节左右占比，自动记住；Ctrl+0 还原预览到中心",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 以上改动都要点右下角「保存」才会写入 toolpie.json",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        card.Child = tips;

        panel.Children.Add(card);
        return panel;
    }

    /// <summary>分栏拖动条：悬停显示「左右拉扯」光标（ProtectedCursor 只能在子类里访问）。</summary>
    private sealed class SplitterBar : ContentControl
    {
        private readonly InputSystemCursor _cursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

        public SplitterBar()
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(1, 0, 0, 0));
        }

        protected override void OnPointerEntered(PointerRoutedEventArgs e)
        {
            ProtectedCursor = _cursor;
            base.OnPointerEntered(e);
        }

        protected override void OnPointerExited(PointerRoutedEventArgs e)
        {
            ProtectedCursor = null;
            base.OnPointerExited(e);
        }
    }

    /// <summary>
    /// 状态栏提示。非 UI 线程调用（如 FileOpenPicker 的 await 完成回调）会自动排回 UI 线程，
    /// 避免 RPC_E_WRONG_THREAD(0x8001010E) 闪退。
    /// </summary>
    private void SetStatus(string text)
    {
        if (_uiQueue != null && !_uiQueue.HasThreadAccess)
        {
            _uiQueue.TryEnqueue(() => SetStatus(text));
            return;
        }
        _status.Text = text;
    }
}