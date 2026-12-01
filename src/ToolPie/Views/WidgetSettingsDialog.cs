using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;

namespace ToolPie.Views;

/// <summary>overlay 内程序组专属设置：标题、应用增删（改动写内存，由宿主落盘）。</summary>
public sealed class WidgetSettingsDialog : ContentDialog
{
    private readonly WidgetInstance _widget;
    private readonly AppsConfig _apps;
    private readonly TextBox _title = new();
    private readonly ListView _list = new();

    public event Action? Saved;

    public WidgetSettingsDialog(XamlRoot root, WindowConfig cfg, AppsConfig apps, WidgetInstance widget)
    {
        XamlRoot = root;
        _widget = widget;
        _apps = apps;
        Title = $"程序组设置 · {widget.Id}";
        PrimaryButtonText = "保存";
        CloseButtonText = "取消";

        _title.Text = widget.Title;
        _title.PlaceholderText = "程序组标题（留空显示 ID）";
        _title.Width = 360;

        RefreshList();
        _list.DisplayMemberPath = "Name";
        _list.Height = 220;
        _list.Width = 360;
        _list.SelectionMode = ListViewSelectionMode.Single;

        var removeBtn = new Button { Content = "移除选中程序" };
        removeBtn.Click += (_, _) =>
        {
            if (_list.SelectedItem is not AppItem item) return;
            _widget.Apps.Remove(item.Id);
            RefreshList();
        };

        var addCombo = new ComboBox { PlaceholderText = "从应用库选择…", Width = 240, DisplayMemberPath = "Name" };
        foreach (var a in _apps.Apps.Where(a => !_widget.Apps.Contains(a.Id)))
            addCombo.Items.Add(a);
        addCombo.SelectionChanged += (_, _) =>
        {
            if (addCombo.SelectedItem is not AppEntry app) return;
            if (!_widget.Apps.Contains(app.Id)) _widget.Apps.Add(app.Id);
            RefreshList();
            addCombo.SelectedItem = null;
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "程序列表" });
        panel.Children.Add(_list);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(removeBtn);
        actions.Children.Add(addCombo);
        panel.Children.Add(actions);
        Content = new ScrollViewer { Content = panel, MaxHeight = 520 };

        PrimaryButtonClick += (_, _) =>
        {
            _widget.Title = _title.Text.Trim();
            Saved?.Invoke();
        };
    }

    private void RefreshList()
    {
        _list.ItemsSource = _widget.Apps
            .Select(id => new AppItem { Id = id, Name = _apps.Apps.FirstOrDefault(a => a.Id == id)?.Name ?? id })
            .ToList();
    }

    private sealed class AppItem
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
    }
}
