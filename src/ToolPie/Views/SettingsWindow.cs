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

/// <summary>普通设置窗口：布局/参数编辑，内容切换走左侧导航。</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly ConfigService _cfg;
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6, 12, 10) };
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;

    private readonly UIElement _layoutPage;
    private readonly List<SettingsSection> _settingsSections;
    private ContentControl _contentHost = null!;
    private StackPanel _navStack = null!;
    private Grid _body = null!;

    private const double NavWidth = 190;
    private const double ContentMin = 340;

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

        // ============ 顶栏布局 ============
        _body = new Grid();
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NavWidth) });            // 0 左侧导航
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
            Text = "· 点「编辑应用列表」增删本框的应用；也可以直接改 toolpie.json",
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
                _cfg.Canvas.Widgets.Remove(widget);
                _contentHost.Content = _layoutPage;
                RebuildNav(null);
                SetStatus($"已删除程序框「{widget.Id}」，记得保存");
            }
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(edit);
        row.Children.Add(del);
        sp.Children.Add(row);
        return sp;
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

    /// <summary>打开某个程序框的编辑对话框（增删程序、提示尺寸）。</summary>
    private void OpenWidgetEditor(WidgetInstance widget)
    {
        try
        {
            var dlg = new WidgetEditorDialog(Content.XamlRoot, _hwnd, _uiQueue, _cfg.Apps, _cfg.Window.Widget, widget);
            dlg.Committed += () =>
            {
                RebuildNav(widget.Id);
                SetStatus($"程序框「{widget.Id}」已更新（保存后生效）");
            };
            _ = dlg.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Error("open widget editor failed: " + ex);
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
            var issues = LayoutValidator.Validate(_cfg.Canvas.Widgets, _cfg.Window.Widget, _cfg.Apps);
            if (issues.Count == 0)
            {
                SetStatus("已全部保存到 toolpie.json（正在显示的面板即时刷新）");
            }
            else
            {
                Log.Warn("layout check: " + string.Join("；", issues));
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
            Log.Error("save all failed: " + ex);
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

    private UIElement BuildLayoutTab()
    {
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(6, 4, 6, 4) };

        var add = new Button
        {
            Content = "＋ 新建程序框（6×6 格）",
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 6, 10, 6),
        };
        add.Click += (_, _) =>
        {
            var w = NewWidget();
            RebuildNav(w.Id);
            SetStatus($"已新建程序框「{w.Id}」，记得保存");
        };
        panel.Children.Add(add);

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
            Text = "· 左侧「程序框 wxxxx」可编辑各框：增删应用、删除程序框",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 程序框的屏幕位置与尺寸直接改 toolpie.json 的 Canvas.Widgets",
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

    /// <summary>新建程序框并加入配置（默认 6×6 格、放原点）。</summary>
    private WidgetInstance NewWidget()
    {
        var candidate = new WidgetInstance
        {
            Id = "w" + Guid.NewGuid().ToString("N")[..6],
            Col = 0,
            Row = 0,
            ColSpan = 6,
            RowSpan = 6,
            Apps = new List<string>(),
        };
        _cfg.Canvas.Widgets.Add(candidate);
        return candidate;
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