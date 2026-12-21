using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Native;
using ToolPie.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace ToolPie.Views;

/// <summary>设置窗口：程序设置（通用参数）+ 组件设置（分组管理），内容切换走左侧导航。</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly Func<ConfigService> _cfgProvider;

    /// <summary>始终取 App 当前实例：配置热加载会整体替换实例（App._config = next），overlay 已重建到新对象图。
    /// 这里现取现用，保证校验/保存永远落最新配置，不会拿旧对象图（缺失 overlay 刚改的组件尺寸）覆盖盘上数据。</summary>
    private ConfigService _cfg => _cfgProvider();
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6, 12, 10) };
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;

    private List<SettingsSection> _settingsSections;
    private ContentControl _contentHost = null!;
    private StackPanel _navStack = null!;
    private Grid _body = null!;

    private const double NavWidth = 190;
    private const double ContentMin = 340;
    /// <summary>左侧导航实际列宽：随内容自适应（下限 NavWidth，上限防内容区被挤没）。</summary>
    private double _navWidth = NavWidth;
    /// <summary>当前选中的导航页序号（跨「程序设置 / 组件设置」两栏连续编号）。
    /// 配置热加载重建导航后按此恢复选中页。</summary>
    private int _selectedNav;

    public event Action? ConfigSaved;
    public event Action? ConfigDismissed;

    public SettingsWindow(Func<ConfigService> cfgProvider)
    {
        _cfgProvider = cfgProvider;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        Title = "ToolPie 设置";
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        _hwnd = WindowNative.GetWindowHandle(this);

        UiStateStore.Load();

        // 页面只构建一次，切换菜单时换 Content，保留各自的编辑状态
        _settingsSections = BuildSettingsSections();

        // 内容必须填满面板宽度（ContentControl 默认 Left 对齐会让 ScrollViewer 收缩到内容宽度，
        // 滚动条跟着贴在内容右缘而不是面板右缘），改 Stretch 后滚动条贴到面板最右侧
        _contentHost = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };

        // ============ 左侧导航：程序设置 / 组件设置 ============
        _navStack = new StackPanel { Spacing = 2 };
        RebuildNav();
        // 导航列表再嵌一层内衬：比卡片暗一档、加细描边，滚动条贴内衬右缘，层级更清楚
        var navScroll = new ScrollViewer
        {
            Content = _navStack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 14, 0), // 右侧空出滚动条专属位置
        };
        // 左侧导航底部固定一行版本号，来自程序集版本（构建时确定，无外部文件依赖）
        var navColumn = new Grid();
        navColumn.RowDefinitions.Add(new RowDefinition());
        navColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var versionText = new TextBlock
        {
            Text = $"v{typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0"}",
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

        // 顶栏布局
        _body = new Grid();
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_navWidth) });            // 0 左侧导航（按内容自适应）
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 1 内容区
        // 每张卡片垫一片错位投影，从最深背景中“浮”起来
        var navHost = LiftCard(navCard);
        var contentHost = LiftCard(contentCard);
        Grid.SetColumn(navHost, 0);
        Grid.SetColumn(contentHost, 1);
        _body.Children.Add(navHost);
        _body.Children.Add(contentHost);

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
        var restore = new Button { Content = "恢复默认" };
        restore.Click += (_, _) => RestoreDefaults();
        actions.Children.Add(restore);
        actions.Children.Add(cancel);
        actions.Children.Add(save);

        var openJson = new Button { Content = "打开 JSON", Margin = new Thickness(0, 0, 10, 0) };
        openJson.Click += (_, _) => OpenJsonFile();
        var openLogs = new Button { Content = "日志目录", Margin = new Thickness(0, 0, 14, 0) };
        openLogs.Click += (_, _) => OpenLogsFolder();

        var footerBar = new Grid();
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(openJson, 0);
        Grid.SetColumn(openLogs, 1);
        Grid.SetColumn(_status, 2);
        Grid.SetColumn(actions, 3);
        footerBar.Children.Add(openJson);
        footerBar.Children.Add(openLogs);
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

        // 设置窗口固定深色外观：内部全部是手工硬编码的深色层级样式，
        // 不跟随浅色系统主题，避免深底黑字不可读（overlay 本体才跟随主题渲染）。
        root.RequestedTheme = ElementTheme.Dark;

        Content = root;
        // 导航列宽需要在元素已入树、模板/字体就绪后才可靠，构造期测量得 0 会被下限夹回 190；
        // 首次布局完成后（Loaded）再实测一次并按结果重排。
        root.Loaded += (_, _) => MeasureNavWidth();
        // 固定窗口尺寸：去掉边框拉伸（WS_THICKFRAME）与最大化（WS_MAXIMIZEBOX），
        // 拖到屏幕边缘也不会被 Aero snap 自动改尺寸。
        Win32.SetWindowLongPtrSafe(_hwnd, Win32.GWL_STYLE,
            new nint((uint)Win32.GetWindowLongPtrSafe(_hwnd, Win32.GWL_STYLE)
                & ~(uint)(Win32.WS_THICKFRAME | Win32.WS_MAXIMIZEBOX)));
        AppWindow.Resize(new SizeInt32(1420, 820));
        // 兜底：任何来源把尺寸改掉（DPI 变更、跨屏等）都立刻拉回固定值
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidSizeChange && (AppWindow.Size.Width != 1420 || AppWindow.Size.Height != 820))
                AppWindow.Resize(new SizeInt32(1420, 820));
        };
        Activate();
    }

    // ==================== 左侧导航 ====================

    /// <summary>
/// 重建左侧菜单：按 section 的 Group 字段输出「程序设置 / 组件设置」两栏。
/// 分组顺序与配置文件顶层结构对应（Window = 程序设置；Widget/Apps/Canvas = 组件设置）。
/// </summary>
    private void RebuildNav()
    {
        _navStack.Children.Clear();

        // 收集全部导航项（跨两栏连续编号），最后统一恢复上次选中页
        var items = new List<(int Index, RadioButton Rb)>();
        void AddNav(string title, UIElement page, bool indent = false)
        {
            var rb = NavItem(title, page, items.Count, indent);
            items.Add((items.Count, rb));
            _navStack.Children.Add(rb);
        }

        _navStack.Children.Add(NavGroup("程序设置"));
        for (var i = 0; i < _settingsSections.Count; i++)
        {
            var s = _settingsSections[i];
            if (s.Group == "组件设置") continue;   // 归到下方组件设置栏
            AddNav(s.Title, s.Page);
        }

        // 组件设置：分组 / 待办面板 / 文件窗是三个同级组件。每个组件就两个大设置——
        // 「组件设置」（该组件类型级样式页）与「具体设置」（该组件每个实例的入口）。
        _navStack.Children.Add(NavGroup("组件设置"));

        // ---- 分组设置：分组组件类型样式 + 每个分组实例的具体设置 ----
        _navStack.Children.Add(NavSubHeader("分组设置"));
        foreach (var s in _settingsSections.Where(s => s.Group == "组件设置"))
            AddNav(s.Title, s.Page, indent: true);   // 组件设置（分组样式页）
        AddNav("具体设置", BuildComponentsPage("apps"), indent: true);

        // ---- 待办设置：待办组件类型样式说明 + 每个待办面板实例的具体设置 ----
        _navStack.Children.Add(NavSubHeader("待办设置"));
        AddNav("组件设置", BuildTodoStylePage(), indent: true);
        AddNav("具体设置", BuildComponentsPage("todo"), indent: true);

        // ---- 文件窗设置：文件窗组件类型样式说明 + 每个文件窗实例的具体设置 ----
        _navStack.Children.Add(NavSubHeader("文件窗设置"));
        AddNav("组件设置", BuildFileStylePage(), indent: true);
        AddNav("具体设置", BuildComponentsPage("file"), indent: true);

        // 恢复上次选中的导航页（序号越界时回退第一项）
        var match = items.FirstOrDefault(x => x.Index == _selectedNav);
        (match.Rb ?? items[0].Rb).IsChecked = true;

        MeasureNavWidth();
    }

    /// <summary>配置被热加载（overlay 写盘 / 外部编辑 toolpie.json）后同步设置窗口：
    /// 用盘上最新配置重建各页面并恢复当前导航页。此后「保存」落在最新实例上，
    /// 不会用旧对象图覆盖 overlay 刚改的组件尺寸。</summary>
    public void RefreshFromConfig()
    {
        try
        {
            _settingsSections = BuildSettingsSections();
            RebuildNav();
            SetStatus("配置已同步（热加载），改动点右下角「保存」写入 toolpie.json");
        }
        catch (Exception ex)
        {
            Log.Error("settings refresh after config hot reload failed: " + ex.Message);
        }
    }

    /// <summary>
    /// 左侧导航按内容自适应宽度：实测最宽导航项 + 滚动条预留/内衬/卡片边距，
    /// 落到 [NavWidth, 380] 避免内容区被挤没。构造期时元素未入树，测量不可靠，
    /// 此时只把结果记到 _navWidth（供列定义使用）；窗口 Loaded / 导航重建后再调一次，
    /// 模板与字体已就绪，实测宽度真实，改列宽即触发重排。
    /// </summary>
    private void MeasureNavWidth()
    {
        var maxW = 0.0;
        foreach (var child in _navStack.Children.OfType<FrameworkElement>())
        {
            child.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            maxW = Math.Max(maxW, child.DesiredSize.Width + child.Margin.Left + child.Margin.Right);
        }
        // 内容外耗材：滚动条预留 14 + 内衬左 6 + 卡片 padding 12 + 卡片 margin 25 + 裕量 8
        const double chrome = 14 + 6 + 12 + 14 + 11 + 8;
        _navWidth = Math.Clamp(maxW + chrome, NavWidth, 380);
        if (_body != null)
        {
            _body.ColumnDefinitions[0].Width = new GridLength(_navWidth);
            _body.InvalidateMeasure();   // 列宽变化让 Grid 重走测量，屏幕上的导航随内容伸开
        }
    }

    private static TextBlock NavGroup(string text)
        => new() { Text = text, Opacity = 0.55, FontSize = 12, Margin = new Thickness(10, 12, 0, 2) };

    /// <summary>二级栏目标题：组件名所在的那一层（本体不挂页，往下才是子页）。</summary>
    private static TextBlock NavSubHeader(string text)
        => new()
        {
            Text = text,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Opacity = 0.92,
            Margin = new Thickness(10, 10, 0, 4),
        };

    private RadioButton NavItem(string title, UIElement page, int index, bool indent = false)
    {
        var rb = new RadioButton
        {
            Content = title,
            GroupName = "settingsNav",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = indent ? new Thickness(22, 0, 4, 0) : new Thickness(4, 0, 4, 0),
        };
        rb.Checked += (_, _) =>
        {
            _selectedNav = index;
            _contentHost.Content = page;
        };
        return rb;
    }

    /// <summary>具体组件设置：按组件类型列出该类型的实例。分组实例可编辑应用；文件窗可编辑文件/文件夹；待办面板暂为只读概览。</summary>
    private UIElement BuildComponentsPage(string type)
    {
        var isTodo = type == "todo";
        var isFile = type == "file";
        var widgets = _cfg.Canvas.Widgets
            .Where(w => isTodo ? w.Type == "todo" : isFile ? w.Type == "file" : w.Type == "apps")
            .ToList();

        var name = isTodo ? "待办面板实例" : isFile ? "文件窗实例" : "分组实例";
        var desc = isTodo
            ? "待办面板的条目在面板底部输入、勾选即完成，记录保留在配置里。此处为实例概览。"
            : isFile
                ? "文件窗把常用文件 / 文件夹钉在面板上：点按文件用系统默认程序打开，点按文件夹直接在资源管理器中打开该目录。在 overlay 中右键文件窗「添加文件 / 文件夹…」，或在下方编辑。"
                : "分组的位置、尺寸、图标尺寸、标题与应用列表，可直接在 overlay 中右键分组编辑，或点下方「编辑应用」。";
        var empty = isTodo
            ? "暂无待办面板：在 overlay 中画布空白处右键「添加组件 → 待办面板」创建。"
            : isFile
                ? "暂无文件窗：在 overlay 中画布空白处右键「添加组件 → 文件窗」创建。"
                : "暂无分组：在 overlay 中画布空白处右键「添加组件 → 分组」创建。";

        var sp = new StackPanel { Spacing = 12, Margin = new Thickness(12, 12, 12, 12) };
        sp.Children.Add(new TextBlock
        {
            Text = name,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 16,
        });
        sp.Children.Add(new TextBlock
        {
            Text = desc,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });

        if (widgets.Count == 0)
            sp.Children.Add(new TextBlock
            {
                Text = empty,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.65,
            });

        foreach (var w in widgets)
        {
            if (isTodo) sp.Children.Add(BuildTodoCard(w));
            else if (isFile) sp.Children.Add(BuildFileCard(w));
            else sp.Children.Add(BuildAppsCard(w));
        }

        sp.Children.Add(new TextBlock
        {
            Text = "以上改动需点右下角「保存」写入 toolpie.json；在 overlay 中的改动则即时生效。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.65,
            Margin = new Thickness(0, 8, 0, 0),
        });
        return new ScrollViewer { Content = sp };
    }

    /// <summary>待办组件样式：说明页（待办面板沿用分组组件样式，无独立样式配置）。</summary>
    private UIElement BuildTodoStylePage()
    {
        var sp = new StackPanel { Spacing = 12, Margin = new Thickness(12, 12, 12, 12) };
        sp.Children.Add(new TextBlock
        {
            Text = "待办面板样式",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 16,
        });
        sp.Children.Add(new TextBlock
        {
            Text = "待办面板沿用了分组组件的整套外观样式（边框、底色、柔光、投影、圆角、Header 标题栏），相关设置在「分组设置」下调整，改动对两者同时生效。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        return new ScrollViewer { Content = sp };
    }

    /// <summary>文件窗组件样式：说明页（文件窗沿用分组组件 + 内部瓷片样式，无独立样式配置）。</summary>
    private UIElement BuildFileStylePage()
    {
        var sp = new StackPanel { Spacing = 12, Margin = new Thickness(12, 12, 12, 12) };
        sp.Children.Add(new TextBlock
        {
            Text = "文件窗样式",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 16,
        });
        sp.Children.Add(new TextBlock
        {
            Text = "文件窗沿用了分组组件 + 内部瓷片的整套外观样式（边框、底色、柔光、投影、圆角、Header 标题栏、图标尺寸、hover 高亮），相关设置在「分组设置」下调整，改动对两者同时生效。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        return new ScrollViewer { Content = sp };
    }

    /// <summary>分组卡片：占格、图标尺寸、应用数/容量 + 「编辑应用」入口。</summary>
    private UIElement BuildAppsCard(WidgetInstance w)
    {
        var capacity = LayoutValidator.Capacity(w, _cfg.Widget);
        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
        };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var info = new StackPanel { Spacing = 4 };
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(w.Title) ? w.Id : $"{w.Title} · {w.Id}",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        var spanText = w.IconSpan > 0 ? $"{w.IconSpan} 格" : "跟随全局";
        info.Children.Add(new TextBlock
        {
            Text = $"{w.ColSpan}×{w.RowSpan} 格 · 图标 {spanText} · 应用 {w.Apps.Count}/{capacity}",
            Opacity = 0.8,
            FontSize = 12,
        });
        Grid.SetColumn(info, 0);
        row.Children.Add(info);

        var edit = new Button { Content = "编辑应用" };
        edit.Click += (_, _) => OpenWidgetEditor(w);
        Grid.SetColumn(edit, 1);
        row.Children.Add(edit);
        card.Child = row;
        return card;
    }

    /// <summary>待办面板卡片：占格、条目总数与已完成数。条目编辑在面板本体（底部输入 / 勾选）。</summary>
    private UIElement BuildTodoCard(WidgetInstance w)
    {
        var total = w.Todos?.Count ?? 0;
        var done = w.Todos?.Count(t => t.Done) ?? 0;
        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
        };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var info = new StackPanel { Spacing = 4 };
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(w.Title) ? w.Id : $"{w.Title} · {w.Id}",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        info.Children.Add(new TextBlock
        {
            Text = $"{w.ColSpan}×{w.RowSpan} 格 · 待办 {total} 项 · 已完成 {done} 项（完成项自动隐藏，记录保留）",
            Opacity = 0.8,
            FontSize = 12,
        });
        Grid.SetColumn(info, 0);
        row.Children.Add(info);
        card.Child = row;
        return card;
    }

    /// <summary>文件窗卡片：占格、条目数 + 「编辑文件 / 文件夹」入口。</summary>
    private UIElement BuildFileCard(WidgetInstance w)
    {
        var files = w.Files?.Count ?? 0;
        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10, 12, 10),
        };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = GridLength.Auto } } };
        var info = new StackPanel { Spacing = 4 };
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(w.Title) ? w.Id : $"{w.Title} · {w.Id}",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        var spanText = w.IconSpan > 0 ? $"{w.IconSpan} 格" : "跟随全局";
        info.Children.Add(new TextBlock
        {
            Text = $"{w.ColSpan}×{w.RowSpan} 格 · 图标 {spanText} · {files} 个文件 / 文件夹",
            Opacity = 0.8,
            FontSize = 12,
        });
        Grid.SetColumn(info, 0);
        row.Children.Add(info);

        var edit = new Button { Content = "编辑文件 / 文件夹" };
        edit.Click += (_, _) => OpenWidgetEditor(w);
        Grid.SetColumn(edit, 1);
        row.Children.Add(edit);
        card.Child = row;
        return card;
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

    /// <summary>打开分组设置（与 overlay 右键打开的是同一个组件）。改动写内存，点「保存」生效。</summary>
    private void OpenWidgetEditor(WidgetInstance widget)
    {
        try
        {
            var dlg = new WidgetSettingsDialog(Content.XamlRoot, _cfg.Widget, _cfg.Apps, widget, _hwnd, _uiQueue);
            dlg.Saved += () =>
            {
                RebuildNav();
                SetStatus($"组件「{widget.Id}」已更新（点右下角保存写入 toolpie.json）");
            };
            _ = dlg.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Error("open widget settings failed: " + ex);
            SetStatus("打开分组设置失败：" + ex.Message);
        }
    }

    /// <summary>右下角「保存」：先完整校验，零错误才落盘（与 Windows Terminal 行为一致）。</summary>
    private void SaveAll()
    {
        try
        {
            SaveWindowConfig();                                  // 收集设置页控件 → 内存
            var issues = ConfigValidator.Validate(_cfg.Root);     // 保存前校验：热键/范围/布局/引用
            if (issues.Count > 0)
            {
                SetStatus($"配置有 {issues.Count} 处错误，未保存（修正后再试）");
                Log.Warn("save rejected, config has issues: " + string.Join("；", issues));
                _ = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = $"配置有 {issues.Count} 处错误 · 未保存",
                    Content = new ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = new TextBlock
                        {
                            Text = "· " + string.Join("\n· ", issues),
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                    CloseButtonText = "返回修改",
                }.ShowAsync();
                return;
            }

            ConfigService.SaveAll(_cfg.Window, _cfg.Widget, _cfg.Apps, _cfg.Canvas);   // 校验通过才真正写盘
            SetStatus("已保存到 toolpie.json（正在显示的面板即时刷新）");
            ConfigSaved?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("save all failed: " + ex);
            SetStatus("保存失败：" + ex.Message);
        }
    }

    /// <summary>恢复默认：确认后把内置 demo 默认整体写盘（旧配置自动备份 .bak），
    /// 重读配置并整页重建（当前页一并刷新为默认值）；overlay 走 hot-reload 自动刷新。</summary>
    private async void RestoreDefaults()
    {
        var dlg = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "恢复默认配置？",
            Content = "将丢弃当前所有设置与组件布局，恢复为内置 demo 默认（8 个系统应用 + 常用程序 / 系统工具 / 待办清单三组件）。\n旧配置会自动备份到 toolpie.json.bak。",
            PrimaryButtonText = "恢复默认",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            ConfigService.ResetToDefault();
            _cfg.Reload();
            _settingsSections = BuildSettingsSections();
            RebuildNav();
            SetStatus("已恢复默认配置（demo），已写入 toolpie.json");
            Log.Info("settings restored to default demo config");
        }
        catch (Exception ex)
        {
            Log.Error("restore defaults failed: " + ex);
            SetStatus("恢复默认失败：" + ex.Message);
        }
    }

    /// <summary>用系统默认编辑器打开配置文件（不存在则先落盘默认值）。</summary>
    private void OpenJsonFile()
    {
        try
        {
            if (!File.Exists(ConfigService.ConfigFile))
                ConfigService.SaveAll(_cfg.Window, _cfg.Widget, _cfg.Apps, _cfg.Canvas);
            Process.Start(new ProcessStartInfo(ConfigService.ConfigFile) { UseShellExecute = true });
            SetStatus("已用默认程序打开 toolpie.json");
        }
        catch (Exception ex)
        {
            Log.Error("open json failed: " + ex.Message);
            SetStatus("打开 JSON 失败：" + ex.Message);
        }
    }

    /// <summary>右下角「日志目录」：在资源管理器里打开日志文件夹，并在首次打开时确保目录存在。</summary>
    private void OpenLogsFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.LogDir);
            Process.Start(new ProcessStartInfo(Log.LogDir) { UseShellExecute = true });
            Log.Info("opened logs folder from settings: " + Log.LogDir);
            SetStatus("已打开日志目录：" + Log.LogDir);
        }
        catch (Exception ex)
        {
            Log.Error("open logs folder failed: " + ex.Message);
            SetStatus("打开日志目录失败：" + ex.Message);
        }
    }

    /// <summary>右下角「取消」：放弃全部内存改动（从盘重读），确保再唤出的面板还是 json 里的样子。</summary>
    private void CancelAll()
    {
        _cfg.Reload();
        ConfigDismissed?.Invoke();
        Close();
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