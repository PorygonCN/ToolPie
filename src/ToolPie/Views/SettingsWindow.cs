using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace ToolPie.Views;

/// <summary>普通设置窗口：布局可视化编辑 / 应用管理 / JSON 文本编辑 / 参数设置。</summary>
public sealed partial class SettingsWindow : Window
{
    private const double PreviewScale = 0.5; // 预览相对真实屏幕的比例

    private readonly ConfigService _cfg;
    private readonly CanvasEditor _editor;
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6, 12, 10) };
    private readonly IntPtr _hwnd;

    private readonly UIElement _layoutPage;
    private readonly UIElement _appsPage;
    private readonly UIElement _jsonPage;
    private readonly UIElement _settingsPage;
    private ContentControl _contentHost = null!;

    public event Action? ConfigSaved;
    public event Action? ConfigDismissed;

    public SettingsWindow(ConfigService cfg)
    {
        _cfg = cfg;
        Title = "ToolPie 设置";
        _hwnd = WindowNative.GetWindowHandle(this);

        _editor = new CanvasEditor(_cfg.Window, _cfg.Apps, _cfg.Canvas, PreviewScale);
        _editor.SomethingChanged += () => SetStatus("布局已改动（尚未保存）");

        // 四个页面只构建一次，切换菜单时换 Content，保留各自的编辑状态
        _layoutPage = BuildLayoutTab();
        _appsPage = BuildAppsTab();
        _jsonPage = BuildJsonTab();
        _settingsPage = BuildSettingsTab();

        _contentHost = new ContentControl { Content = _layoutPage };

        // 仿 Windows Terminal：左侧圆角导航卡片 + 右侧内容卡片，浮在深灰底上形成层级
        var menu = new ListView
        {
            Width = 180,
            Background = null,
            ItemsSource = new[] { "布局", "应用", "JSON", "设置" },
            SelectedIndex = 0,
        };
        menu.SelectionChanged += (_, e) =>
        {
            _contentHost.Content = menu.SelectedIndex switch
            {
                0 => _layoutPage,
                1 => _appsPage,
                2 => _jsonPage,
                _ => _settingsPage,
            };
        };

        var navCard = new Border
        {
            Child = menu,
            Background = UiColor.Brush("#2B2B2B", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 11, 14),
            Padding = new Thickness(6, 8, 6, 8),
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var contentCard = new Border
        {
            Child = _contentHost,
            Background = UiColor.Brush("#262626", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 14, 14),
            Padding = new Thickness(12),
        };

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(navCard, 0);
        Grid.SetColumn(contentCard, 1);
        body.Children.Add(navCard);
        body.Children.Add(contentCard);

        // 顶部标题行：说明文字
        var header = new Grid { Margin = new Thickness(14, 12, 14, 10) };
        var hint = new TextBlock
        {
            Text = "改动保存后立即生效：下次唤出时会刷新；面板正在显示时也会即时重绘。",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
        };
        header.Children.Add(hint);

        // 底部操作栏卡片：左侧状态文本，右侧固定的 取消/保存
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

        var footerBar = new Grid();
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_status, 0);
        Grid.SetColumn(actions, 1);
        footerBar.Children.Add(_status);
        footerBar.Children.Add(actions);

        var footer = new Border
        {
            Child = footerBar,
            Background = UiColor.Brush("#2B2B2B", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 14, 14),
            Padding = new Thickness(14, 8, 14, 8),
        };

        var root = new Grid { Background = UiColor.Brush("#1C1C1C", 1) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(header, 0);
        Grid.SetRow(body, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(header);
        root.Children.Add(body);
        root.Children.Add(footer);

        Content = root;
        AppWindow.Resize(new SizeInt32(1180, 780));
        Activate();
    }

    /// <summary>右下角「保存」：设置页控件 + 应用库 + 画布布局全部写入对应 json。</summary>
    private void SaveAll()
    {
        try
        {
            SaveWindowConfig();                                            // 收集设置页控件 → window.json
            ConfigService.WriteAtomic(ConfigService.AppsFile, _cfg.Apps,
                "// 应用库：path 支持 .exe 或 .lnk；icon 留空则自动提取");   // apps.json
            SaveCanvas();                                                  // canvas.json（含占格/容量校验）
            SetStatus("全部设置已保存：window.json / apps.json / canvas.json");
        }
        catch (Exception ex)
        {
            Log.Write("save all failed: " + ex);
            SetStatus("保存失败：" + ex.Message);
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
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        var add = new Button { Content = "新建程序框" };
        var tip = new TextBlock
        {
            Text = "拖动预览中的程序框可调整位置与尺寸；改动在右下角「保存」时写入",
            Margin = new Thickness(10, 6, 0, 0),
            Opacity = 0.7,
            VerticalAlignment = VerticalAlignment.Center,
        };

        add.Click += (_, _) => { _editor.AddWidget(); SetStatus("已新建组件，记得保存"); };

        add.Margin = new Thickness(0, 0, 8, 0);
        bar.Children.Add(add);
        bar.Children.Add(tip);

        Grid.SetRow(bar, 0);
        grid.Children.Add(bar);

        var preview = new Grid
        {
            Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = Math.Round(Native.Win32.GetSystemMetrics(0) * PreviewScale),
            Height = Math.Round(Native.Win32.GetSystemMetrics(1) * PreviewScale),
        };
        preview.Children.Add(_editor);

        Grid.SetRow(preview, 1);
        grid.Children.Add(preview);

        return grid;
    }

    private void SaveCanvas()
    {
        ConfigService.WriteAtomic(ConfigService.CanvasFile, _cfg.Canvas,
            "// 画布布局：位置与尺寸一律以「格子数」表达");

        // 保存时顺带体检：组件格大小与框的占格是否匹配、应用是否放得下
        var issues = LayoutValidator.Validate(_cfg.Canvas.Widgets, _cfg.Window.Widget, _cfg.Apps);
        if (issues.Count == 0)
        {
            SetStatus("布局已保存到 canvas.json（组件尺寸与占格匹配）");
        }
        else
        {
            var note = string.Join("；", issues);
            Log.Write("layout check: " + note);
            SetStatus($"布局已保存，但有 {issues.Count} 处不匹配：{note}");
        }

        ConfigSaved?.Invoke();
    }

    private void SetStatus(string text) => _status.Text = text;
}
