using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.UI;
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
/// 预览中点击程序框弹出的编辑窗：增删该框的应用（文件选择 / 从库添加 / 移除）。
/// 改动直接写内存的 Apps 库与该 widget，不落盘；由设置窗口右下角「保存」统一写入。
/// </summary>
public sealed class WidgetEditorDialog : ContentDialog
{
    private readonly AppsConfig _apps;
    private readonly WidgetInstance _widget;
    private readonly WidgetStyleConfig _style;
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;
    private readonly ListView _list;
    private readonly ComboBox _libraryBox;
    private readonly TextBlock _status;
    private readonly Button _removeBtn;

    /// <summary>对话框关闭时触发（预览随后刷新）。</summary>
    public event Action? Committed;

    public WidgetEditorDialog(
        XamlRoot root,
        IntPtr hwnd,
        DispatcherQueue uiQueue,
        AppsConfig apps,
        WidgetStyleConfig style,
        WidgetInstance widget)
    {
        _apps = apps;
        _widget = widget;
        _style = style;
        _hwnd = hwnd;
        _uiQueue = uiQueue;

        XamlRoot = root;
        Title = $"程序框编辑 · {widget.Id}";
        PrimaryButtonText = "完成";
        CloseButtonText = "取消";
        DefaultButton = ContentDialogButton.Primary;

        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.6,
        };

        var hint = new TextBlock
        {
            Text = $"共 {_widget.Apps.Count} 个应用 · 尺寸 {widget.ColSpan}×{widget.RowSpan}（格）",
            Opacity = 0.7,
        };

        _list = new ListView
        {
            Height = 230,
            SelectionMode = ListViewSelectionMode.Single,
            DisplayMemberPath = "Name",
            ItemsSource = Entries(),
        };

        var pickBtn = new Button { Content = "添加 exe / 快捷方式…" };
        pickBtn.Click += OnPickFile;

        _removeBtn = new Button { Content = "移除选中", IsEnabled = false };
        _removeBtn.Click += OnRemove;
        _list.SelectionChanged += (_, _) => _removeBtn.IsEnabled = _list.SelectedItem != null;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(pickBtn);
        buttons.Children.Add(_removeBtn);

        var libraryLabel = new TextBlock
        {
            Text = "从库中添加：",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.75,
        };
        _libraryBox = new ComboBox
        {
            MinWidth = 170,
            DisplayMemberPath = "Name",
            PlaceholderText = "选择库中的应用",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        RefreshLibrary();

        var libAddBtn = new Button { Content = "添加", Margin = new Thickness(6, 0, 0, 0) };
        libAddBtn.Click += OnAddFromLibrary;

        var libraryRow = new Grid { ColumnSpacing = 8 };
        libraryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        libraryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        libraryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(libraryLabel, 0);
        Grid.SetColumn(_libraryBox, 1);
        Grid.SetColumn(libAddBtn, 2);
        libraryRow.Children.Add(libraryLabel);
        libraryRow.Children.Add(_libraryBox);
        libraryRow.Children.Add(libAddBtn);

        var panel = new StackPanel { Spacing = 12, MinWidth = 380 };
        panel.Children.Add(hint);
        panel.Children.Add(_list);
        panel.Children.Add(buttons);
        panel.Children.Add(libraryRow);
        panel.Children.Add(_status);
        Content = panel;

        _status.Text = "改动即时生效，点右下角「保存」后写入 toolpie.json";

        Closed += (_, _) => Committed?.Invoke();
    }

    private List<AppEntry> Entries()
        => _widget.Apps
            .Select(id => _apps.Apps.FirstOrDefault(a => a.Id == id))
            .Where(a => a != null)
            .Cast<AppEntry>()
            .ToList();

    private void RefreshLibrary()
    {
        var free = _apps.Apps.Where(a => !_widget.Apps.Contains(a.Id)).ToList();
        _libraryBox.ItemsSource = free;
        _libraryBox.SelectedIndex = free.Count > 0 ? 0 : -1;
    }

    private void OnPickFile(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.ViewMode = PickerViewMode.List;
            picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
            picker.FileTypeFilter.Add(".exe");
            picker.FileTypeFilter.Add(".lnk");

            _ = PickAsync(picker);
        }
        catch (Exception ex)
        {
            Log.Error("widget picker init failed: " + ex);
            _status.Text = "选择文件失败：" + ex.Message;
        }
    }

    private async System.Threading.Tasks.Task PickAsync(FileOpenPicker picker)
    {
        try
        {
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            UiSafe(() =>
            {
                var added = AddFromPath(file.Path);
                if (added) ApplyCapacityHint($"已添加：{Path.GetFileName(file.Path)}");
                else _status.Text = "未添加（重复，或不支持的类型）";
            });
        }
        catch (Exception ex)
        {
            Log.Error("widget picker failed: " + ex);
            UiSafe(() => _status.Text = "选择文件失败：" + ex.Message);
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_list.SelectedItem is not AppEntry sel) return;
        _widget.Apps.Remove(sel.Id);
        RefreshList();
        _status.Text = $"已移除：{sel.Name}（保存后生效）";
    }

    private void OnAddFromLibrary(object sender, RoutedEventArgs e)
    {
        if (_libraryBox.SelectedItem is not AppEntry sel) return;
        if (_widget.Apps.Contains(sel.Id)) return;
        _widget.Apps.Add(sel.Id);
        RefreshList();
        ApplyCapacityHint($"已加入：{sel.Name}");
    }

    /// <summary>添加成功后的状态提示：若超过容量，明确告知多出的应用不会显示。</summary>
    private void ApplyCapacityHint(string prefix)
    {
        var capacity = LayoutValidator.Capacity(_widget, _style);
        _status.Text = _widget.Apps.Count > capacity
            ? $"{prefix}（此框容量 {capacity}，多出的不会显示——请把框做大）"
            : prefix + "（保存后生效）";
    }

    private void RefreshList()
    {
        _list.ItemsSource = null;
        _list.ItemsSource = Entries();
        RefreshLibrary();
    }

    /// <summary>安全切回 UI 线程执行（FileOpenPicker 的 await 完成后可能不在 UI 线程）。</summary>
    private void UiSafe(Action action)
    {
        if (_uiQueue == null || _uiQueue.HasThreadAccess) action();
        else _uiQueue.TryEnqueue(() => action());
    }

    /// <summary>加入应用库（若已存在则复用）+ 挂钩到本程序框。返回是否新增。</summary>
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
            return true;
        }

        var app = new AppEntry
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Name = Path.GetFileNameWithoutExtension(full),
            Path = full,
            Icon = null,
        };
        _apps.Apps.Add(app);
        _widget.Apps.Add(app.Id);
        return true;
    }
}