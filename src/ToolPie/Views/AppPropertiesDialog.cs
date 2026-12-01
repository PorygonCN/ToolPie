using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;

namespace ToolPie.Views;

/// <summary>程序快捷方式属性：名称、路径、启动参数、工作目录、提权。</summary>
public sealed class AppPropertiesDialog : ContentDialog
{
    private readonly AppEntry _app;
    private readonly TextBox _name = new();
    private readonly TextBox _path = new();
    private readonly TextBox _args = new();
    private readonly TextBox _workDir = new();
    private readonly CheckBox _runAs = new();

    public event Action? Saved;

    public AppPropertiesDialog(XamlRoot root, AppEntry app)
    {
        XamlRoot = root;
        _app = app;
        Title = $"属性 · {app.Name}";
        PrimaryButtonText = "保存";
        CloseButtonText = "取消";

        _name.Text = app.Name;
        _path.Text = app.Path;
        _args.Text = app.Args;
        _workDir.Text = app.WorkingDirectory;
        _runAs.IsChecked = app.RunAs;
        _path.IsReadOnly = true; // 路径从文件选择来，属性页不改（避免指向非法程序）

        var panel = new StackPanel { Spacing = 10, Width = 420 };
        panel.Children.Add(Row("名称", _name));
        panel.Children.Add(Row("路径", _path));
        panel.Children.Add(Row("启动参数", _args));
        panel.Children.Add(Row("工作目录", _workDir));
        panel.Children.Add(_runAs);
        _runAs.Content = "以管理员身份运行";
        Content = new ScrollViewer { Content = panel, MaxHeight = 480 };

        PrimaryButtonClick += (_, _) =>
        {
            _app.Name = string.IsNullOrWhiteSpace(_name.Text) ? _app.Name : _name.Text.Trim();
            _app.Args = _args.Text.Trim();
            _app.WorkingDirectory = _workDir.Text.Trim();
            _app.RunAs = _runAs.IsChecked ?? false;
            Saved?.Invoke();
        };
    }

    private static StackPanel Row(string label, FrameworkElement input)
        => new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = label, Width = 72, VerticalAlignment = VerticalAlignment.Center },
                input,
            },
        };
}
