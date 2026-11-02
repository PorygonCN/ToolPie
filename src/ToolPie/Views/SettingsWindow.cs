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

        // 左侧菜单（仿 Windows Terminal 设置页：左菜单 + 右内容）
        var menu = new ListView
        {
            Width = 170,
            Margin = new Thickness(12, 12, 8, 12),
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

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var divider = new Border
        {
            Width = 1,
            Margin = new Thickness(0, 10, 0, 10),
            Background = UiColor.Brush("#FFFFFF", 0.08),
        };

        Grid.SetColumn(menu, 0);
        Grid.SetColumn(divider, 0);
        Grid.SetColumn(_contentHost, 1);
        body.Children.Add(menu);
        body.Children.Add(divider);
        body.Children.Add(_contentHost);

        // 底部状态行 + 右下角固定的 保存/取消（浮动在最上层，不占布局）
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var hint = new TextBlock
        {
            Text = "改动保存后立即生效：下次唤出时会刷新；面板正在显示时也会即时重绘。",
            Margin = new Thickness(12, 10, 12, 6),
            Opacity = 0.8,
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 16, 12),
        };
        var cancel = new Button { Content = "取消" };
        var save = new Button
        {
            Content = "保存",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        cancel.Click += (_, _) => CancelAll();
        save.Click += (_, _) => SaveAll();
        actions.Children.Add(cancel);
        actions.Children.Add(save);

        Grid.SetRow(hint, 0);
        Grid.SetRow(body, 1);
        Grid.SetRow(_status, 2);
        root.Children.Add(hint);
        root.Children.Add(body);
        root.Children.Add(_status);
        root.Children.Add(actions);   // 最后加入 = 最上层，天然悬浮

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
