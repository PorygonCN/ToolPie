using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;
using ToolPie.Core.Apps;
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
    /// <summary>后台扫描到的本机已安装程序（尚未入库），供下拉快捷添加。</summary>
    private List<LibraryOption> _installed = new();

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

        // 文件窗：标题 + 图标尺寸 + 文件/文件夹列表（增删走专用拾取器），不走应用库
        if (widget.Type == "file")
        {
            BuildFileMode();
            return;
        }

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

        // 从库添加（库 = 配置里的应用 + 后台扫描到的本机已安装程序）
        _libraryBox.PlaceholderText = "从应用库选择…";
        _libraryBox.Width = 220;
        _libraryBox.DisplayMemberPath = "Name";
        RefreshLibrary();
        var libAddBtn = new Button { Content = "加入" };
        libAddBtn.Click += (_, _) =>
        {
            if (_libraryBox.SelectedItem is not LibraryOption opt) return;
            if (opt.Entry != null)
            {
                if (_widget.Apps.Contains(opt.Entry.Id)) return;
                _widget.Apps.Add(opt.Entry.Id);
                RefreshList();
                ApplyCapacityHint($"已加入：{opt.Name}");
                return;
            }

            var app = AddFromPath(opt.Path ?? "");
            if (app == null) return;
            // 刚入库的条目改用快捷方式的显示名（AddFromPath 默认取 exe 文件名）
            var exeName = Path.GetFileNameWithoutExtension(app.Path);
            if (string.IsNullOrWhiteSpace(app.Name)
                || string.Equals(app.Name, exeName, StringComparison.OrdinalIgnoreCase))
                app.Name = opt.Name;
            RefreshList();
            ApplyCapacityHint($"已加入：{opt.Name}");
        };
        var libRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        libRow.Children.Add(_libraryBox);
        libRow.Children.Add(libAddBtn);

        // 图标尺寸预设
        PopulateIconSizes();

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

        PrimaryButtonClick += (_, _) => HandleSave();

        // 后台扫描本机已安装程序（开始菜单），完成后汇入「从应用库选择」下拉
        _ = LoadInstalledAsync();
    }

    /// <summary>保存：标题 + 图标尺寸写回内存条目，交给调用方决定落盘时机。</summary>
    private void HandleSave()
    {
        _widget.Title = _title.Text.Trim();
        _widget.IconSpan = (_iconSize.SelectedItem as ComboBoxItem)?.Tag is int span ? span : 0;
        Saved?.Invoke();
    }

    /// <summary>图标尺寸预设下拉（两种组件模式共用）。</summary>
    private void PopulateIconSizes()
    {
        foreach (var (label, span) in IconSizes)
        {
            var item = new ComboBoxItem { Content = label, Tag = span };
            _iconSize.Items.Add(item);
            if (span == _widget.IconSpan) _iconSize.SelectedItem = item;
        }
        if (_iconSize.SelectedItem == null) _iconSize.SelectedIndex = 0;
        _iconSize.Width = 380;
    }

    // ==================== 文件窗模式 ====================

    /// <summary>文件窗设置面板：标题、图标尺寸、文件/文件夹列表 + 添加文件 / 添加文件夹 / 移除。</summary>
    private void BuildFileMode()
    {
        Title = $"文件窗设置 · {_widget.Id}";
        RefreshFileList();
        _list.DisplayMemberPath = "Path";
        _list.Height = 200;
        _list.Width = 380;
        _list.SelectionMode = ListViewSelectionMode.Single;

        var removeBtn = new Button { Content = "移除选中" };
        removeBtn.Click += (_, _) =>
        {
            if (_list.SelectedItem is not FileItem item) return;
            _widget.Files.RemoveAll(f => string.Equals(f.Path, item.Path, StringComparison.OrdinalIgnoreCase));
            RefreshFileList();
            _status.Text = $"已移除：{item.Name}";
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(removeBtn);
        if (_hwnd != IntPtr.Zero)
        {
            var addFiles = new Button { Content = "添加文件…" };
            addFiles.Click += (_, _) => _ = PickFilesAsync();
            actions.Children.Add(addFiles);

            var addFolder = new Button { Content = "添加文件夹…" };
            addFolder.Click += (_, _) => _ = PickFolderAsync();
            actions.Children.Add(addFolder);
        }

        PopulateIconSizes();

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "图标尺寸" });
        panel.Children.Add(_iconSize);
        panel.Children.Add(new TextBlock { Text = "文件 / 文件夹列表（点按：文件用默认程序打开，文件夹在资源管理器打开该目录）" });
        panel.Children.Add(_list);
        panel.Children.Add(actions);
        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel, MaxHeight = 540 };

        PrimaryButtonClick += (_, _) => HandleSave();
    }

    /// <summary>多选任意文件加入文件窗。</summary>
    private async System.Threading.Tasks.Task PickFilesAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.ComputerFolder,
            };
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");   // 任意文件类型

            var files = await picker.PickMultipleFilesAsync();
            if (files == null || files.Count == 0) return;

            var added = AddFilePaths(files.Select(f => f.Path));
            UiSafe(() =>
            {
                RefreshFileList();
                _status.Text = added == 0 ? "未添加（重复或路径为空）" : $"已添加 {added} 个文件";
            });
        }
        catch (Exception ex)
        {
            Log.Error("file widget picker failed: " + ex);
            UiSafe(() => _status.Text = "选择文件失败：" + ex.Message);
        }
    }

    /// <summary>选一个文件夹加入文件窗（FolderPicker 单选；FileTypeFilter 需至少一条，补 "*"）。</summary>
    private async System.Threading.Tasks.Task PickFolderAsync()
    {
        try
        {
            var picker = new FolderPicker
            {
                SuggestedStartLocation = PickerLocationId.ComputerFolder,
            };
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");

            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;

            var added = AddFilePaths(new[] { folder.Path });
            UiSafe(() =>
            {
                RefreshFileList();
                _status.Text = added > 0 ? $"已添加文件夹：{folder.Name}" : "未添加（重复）";
            });
        }
        catch (Exception ex)
        {
            Log.Error("file widget folder picker failed: " + ex);
            UiSafe(() => _status.Text = "选择文件夹失败：" + ex.Message);
        }
    }

    /// <summary>把一批路径加入文件窗条目（规范化 + 去重），返回新增条数。</summary>
    private int AddFilePaths(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            string full;
            try { full = Path.GetFullPath(path); }
            catch { continue; }
            if (_widget.Files.Any(f => string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase))) continue;
            _widget.Files.Add(new FileEntry { Name = "", Path = full });
            added++;
        }
        return added;
    }

    private void RefreshFileList()
    {
        _list.ItemsSource = _widget.Files
            .Select(f => new FileItem { Name = ListName(f), Path = f.Path })
            .ToList();
    }

    /// <summary>列表显示名：自定义名优先，否则取路径的文件名 / 文件夹名（根路径显示路径本身）。</summary>
    private static string ListName(FileEntry f)
    {
        if (!string.IsNullOrWhiteSpace(f.Name)) return f.Name;
        var trimmed = (f.Path ?? "").TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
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
                    if (AddFromPath(path) != null) ok++;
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

    /// <summary>加入应用库（若已存在则复用）+ 挂钩到本分组。返回应用条目；未加入（类型不支持/已挂本分组）返回 null。</summary>
    private AppEntry? AddFromPath(string path)
    {
        var ext = Path.GetExtension(path);
        if (!string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
            return null;

        var full = Path.GetFullPath(path);
        var existing = _apps.Apps.FirstOrDefault(a => string.Equals(a.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (_widget.Apps.Contains(existing.Id)) return null;
            _widget.Apps.Add(existing.Id);
            RefreshList();
            return existing;
        }

        var app = new AppEntry { Id = Guid.NewGuid().ToString("N")[..8], Name = Path.GetFileNameWithoutExtension(full), Path = full };
        _apps.Apps.Add(app);
        _widget.Apps.Add(app.Id);
        RefreshList();
        return app;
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

    /// <summary>刷新「从应用库选择」：配置里未挂本分组的应用 + 后台扫描到的本机已安装程序（去重）。</summary>
    private void RefreshLibrary()
    {
        var inWidget = new HashSet<string>(_widget.Apps);
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in _apps.Apps)
            if (!string.IsNullOrWhiteSpace(a.Path)) occupied.Add(a.Path);

        var options = new List<LibraryOption>();
        foreach (var app in _apps.Apps.Where(a => !inWidget.Contains(a.Id)))
            options.Add(new LibraryOption { Name = app.Name, Entry = app });
        foreach (var inst in _installed)
        {
            if (inst.Path is not string path) continue;
            if (occupied.Contains(path)) continue;
            options.Add(new LibraryOption { Name = inst.Name, Path = path });
        }

        _libraryBox.ItemsSource = options;
        _libraryBox.SelectedIndex = options.Count > 0 ? 0 : -1;
    }

    /// <summary>后台扫描开始菜单已安装程序（当前用户 + 所有用户），完成后并进下拉。</summary>
    private async System.Threading.Tasks.Task LoadInstalledAsync()
    {
        var items = await System.Threading.Tasks.Task.Run(() => InstalledAppsScanner.Scan(lnk => IconService.ResolveLnkTarget(lnk)));
        UiSafe(() =>
        {
            _installed = items
                .Select(i => new LibraryOption { Name = i.Name, Path = i.Path })
                .ToList();
            RefreshLibrary();
            if (string.IsNullOrEmpty(_status.Text))
                _status.Text = $"已扫描到 {items.Count} 个已安装程序，可下拉选择添加";
        });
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

    /// <summary>文件窗列表条目：Name 为显示名（列表展示用），Path 为完整路径。</summary>
    private sealed class FileItem
    {
        public string Name { get; init; } = "";
        public string Path { get; init; } = "";
    }

    /// <summary>「从应用库选择」下拉条目：Entry 来自配置库；Path 是扫描到的已安装程序（入库前暂存）。</summary>
    private sealed class LibraryOption
    {
        public string Name { get; init; } = "";
        public AppEntry? Entry { get; init; }
        public string? Path { get; init; }
    }
}
