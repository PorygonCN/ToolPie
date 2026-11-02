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

    public event Action? ConfigSaved;

    public SettingsWindow(ConfigService cfg)
    {
        _cfg = cfg;
        Title = "ToolPie 设置";
        _hwnd = WindowNative.GetWindowHandle(this);

        _editor = new CanvasEditor(_cfg.Window, _cfg.Apps, _cfg.Canvas, PreviewScale);
        _editor.SomethingChanged += () => SetStatus("布局已改动（尚未保存）");

        var tabs = new TabView { IsAddTabButtonVisible = false };
        tabs.TabItems.Add(Tab("布局", BuildLayoutTab()));
        tabs.TabItems.Add(Tab("应用", BuildAppsTab()));
        tabs.TabItems.Add(Tab("JSON", BuildJsonTab()));
        tabs.TabItems.Add(Tab("设置", BuildSettingsTab()));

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

        Grid.SetRow(hint, 0);
        Grid.SetRow(tabs, 1);
        Grid.SetRow(_status, 2);

        root.Children.Add(hint);
        root.Children.Add(tabs);
        root.Children.Add(_status);

        Content = root;
        AppWindow.Resize(new SizeInt32(1120, 760));
        Activate();
    }

    private static TabViewItem Tab(string header, UIElement content)
        => new() { Header = header, Content = content };

    private UIElement BuildLayoutTab()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        var add = new Button { Content = "新建程序框" };
        var save = new Button { Content = "保存布局" };
        var reload = new Button { Content = "放弃改动并重载" };

        add.Click += (_, _) => { _editor.AddWidget(); SetStatus("已新建组件，记得保存"); };
        save.Click += (_, _) => SaveCanvas();
        reload.Click += (_, _) => { _editor.Render(); SetStatus("已按 json 重新加载预览"); };

        foreach (var b in new FrameworkElement[] { add, save, reload })
        {
            b.Margin = new Thickness(0, 0, 8, 0);
            bar.Children.Add(b);
        }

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
