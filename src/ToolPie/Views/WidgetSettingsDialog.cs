using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace ToolPie.Views;

/// <summary>
/// 分组设置（overlay 与设置面板共用）：标题、图标尺寸、应用增删（文件 / 库 / 移除）。
/// 改动写内存，由调用方决定落盘时机。
/// </summary>
public sealed class WidgetSettingsDialog : ContentDialog
{
    private readonly WidgetInstance _widget;
    private readonly AppsConfig _apps;
    private readonly WidgetStyleConfig _style;
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue? _uiQueue;
    private readonly TextBox _title = new();
    private readonly ListView _list = new();
    private readonly ComboBox _iconSize = new();
    private readonly ComboBox _libraryBox = new();
    private readonly TextBlock _status = new();

    /// <summary>图标尺寸预设：显示文本 → IconSpan 值（0=跟随全局）。</summary>
    private static readonly (string Label, int Span)[] IconSizes =
    {
        ("跟随全局", 0),
        ("小（1 格）", 1),
        ("中（2 格）", 2),
        ("大（3 格）", 3),
    };

    public event Action? Saved;

    /// <param name="hwnd">宿主窗口句柄（文件选择用；IntPtr.Zero 时隐藏「添加 exe」按钮）。</param>
    public WidgetSettingsDialog(
        XamlRoot root,
        WidgetStyleConfig style,
        AppsConfig apps,
        WidgetInstance widget,
        IntPtr hwnd = default,
        DispatcherQueue? uiQueue = null)
    {
        XamlRoot = root;
        _widget = widget;
        _apps = apps;
        _style = style;
        _hwnd = hwnd;
        _uiQueue = uiQueue;

        Title = $"分组设置 · {widget.Id}";
        PrimaryButtonText = "保存";
        CloseButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;

        _status.TextWrapping = TextWrapping.Wrap;
        _status.FontSize = 11;
        _status.Opacity = 0.65;

        _title.Text = widget.Title;
        _title.PlaceholderText = "分组标题（留空显示 ID）";
        _title.Width = 380;

        RefreshList();
        _list.DisplayMemberPath = "Name";
        _list.Height = 200;
        _list.Width = 380;
        _list.SelectionMode = ListViewSelectionMode.Single;

        var removeBtn = new Button { Content = "移除选中" };
        removeBtn.Click += (_, _) =>
        {
            if (_list.SelectedItem is not AppItem item) return;
            _widget.Apps.Remove(item.Id);
            RefreshList();
            _status.Text = $"已移除：{item.Name}";
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(removeBtn);
        if (_hwnd != IntPtr.Zero)
        {
            var pickBtn = new Button { Content = "添加 exe / 快捷方式…" };
            pickBtn.Click += (_, _) =>
            {
                try
                {
                    var picker = new FileOpenPicker
                    {
                        ViewMode = PickerViewMode.List,
                        SuggestedStartLocation = PickerLocationId.ComputerFolder,
                    };
                    InitializeWithWindow.Initialize(picker, _hwnd);
                    picker.FileTypeFilter.Add(".exe");
                    picker.FileTypeFilter.Add(".lnk");
                    _ = PickAsync(picker);
                }
                catch (Exception ex)
                {
                    Log.Error("widget settings picker init failed: " + ex);
                    _status.Text = "选择文件失败：" + ex.Message;
                }
            };
            actions.Children.Add(pickBtn);
        }

        // 从库添加
        _libraryBox.PlaceholderText = "从应用库选择…";
        _libraryBox.Width = 220;
        _libraryBox.DisplayMemberPath = "Name";
        RefreshLibrary();
        var libAddBtn = new Button { Content = "加入" };
        libAddBtn.Click += (_, _) =>
        {
            if (_libraryBox.SelectedItem is not AppEntry app) return;
            if (!_widget.Apps.Contains(app.Id))
            {
                _widget.Apps.Add(app.Id);
                RefreshList();
                ApplyCapacityHint($"已加入：{app.Name}");
            }
        };
        var libRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        libRow.Children.Add(_libraryBox);
        libRow.Children.Add(libAddBtn);

        // 图标尺寸预设
        foreach (var (label, span) in IconSizes)
        {
            var item = new ComboBoxItem { Content = label, Tag = span };
            _iconSize.Items.Add(item);
            if (span == widget.IconSpan) _iconSize.SelectedItem = item;
        }
        if (_iconSize.SelectedItem == null) _iconSize.SelectedIndex = 0;
        _iconSize.Width = 380;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "图标尺寸" });
        panel.Children.Add(_iconSize);
        panel.Children.Add(new TextBlock { Text = "程序列表" });
        panel.Children.Add(_list);
        panel.Children.Add(actions);
        panel.Children.Add(libRow);
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel, MaxHeight = 540 };

        PrimaryButtonClick += (_, _) =>
        {
            _widget.Title = _title.Text.Trim();
            _widget.IconSpan = (_iconSize.SelectedItem as ComboBoxItem)?.Tag is int span ? span : 0;
            Saved?.Invoke();
        };
    }

    private async System.Threading.Tasks.Task PickAsync(FileOpenPicker picker)
    {
        try
        {
            var files = await picker.PickMultipleFilesAsync();
            if (files == null || files.Count == 0) return;
            var paths = files.Select(f => f.Path).ToList();
            UiSafe(() =>
            {
                var ok = 0;
                var dups = 0;
                foreach (var path in paths)
                {
                    if (AddFromPath(path)) ok++;
                    else dups++;
                }
                RefreshList();
                if (ok > 0)
                    ApplyCapacityHint(dups > 0 ? $"已添加 {ok} 个（{dups} 个重复/不支持）" : $"已添加 {ok} 个程序");
                else
                    _status.Text = "未添加（重复，或不支持的类型）";
            });
        }
        catch (Exception ex)
        {
            Log.Error("widget settings picker failed: " + ex);
            UiSafe(() => _status.Text = "选择文件失败：" + ex.Message);
        }
    }

    /// <summary>加入应用库（若已存在则复用）+ 挂钩到本分组。返回是否新增。</summary>
    private bool AddFromPath(string path)
    {
        var ext = Path.GetExtension(path);
        if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
            return false;

        var full = Path.GetFullPath(path);
        var existing = _apps.Apps.FirstOrDefault(a => string.Equals(a.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (_widget.Apps.Contains(existing.Id)) return false;
            _widget.Apps.Add(existing.Id);
            RefreshList();
            return true;
        }

        var app = new AppEntry { Id = Guid.NewGuid().ToString("N")[..8], Name = Path.GetFileNameWithoutExtension(full), Path = full };
        _apps.Apps.Add(app);
        _widget.Apps.Add(app.Id);
        RefreshList();
        return true;
    }

    private void ApplyCapacityHint(string prefix)
    {
        var capacity = LayoutValidator.Capacity(_widget, _style);
        _status.Text = _widget.Apps.Count > capacity
            ? $"{prefix}（当前容量 {capacity}，多出的不会显示——可增大图标尺寸对应格数或框尺寸）"
            : prefix + "（保存后生效）";
    }

    private void RefreshList()
    {
        _list.ItemsSource = _widget.Apps
            .Select(id => new AppItem { Id = id, Name = _apps.Apps.FirstOrDefault(a => a.Id == id)?.Name ?? id })
            .ToList();
        RefreshLibrary();
    }

    private void RefreshLibrary()
    {
        var free = _apps.Apps.Where(a => !_widget.Apps.Contains(a.Id)).ToList();
        _libraryBox.ItemsSource = free;
        _libraryBox.SelectedIndex = free.Count > 0 ? 0 : -1;
    }

    private void UiSafe(Action action)
    {
        if (_uiQueue == null || _uiQueue.HasThreadAccess) action();
        else _uiQueue.TryEnqueue(() => action());
    }

    private sealed class AppItem
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
    }
}
