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
/// 组件设置（overlay 与设置面板共用），分两节：
/// ① 外观 · 跟随全局默认——每个实例可逐项取消「跟随」单独覆盖，未覆盖项跟随全局组件默认（Widget 节）；
/// ② 特殊设置项——标题、图标尺寸、应用 / 待办 / 文件列表等组件自己的内容（不映射全局默认）。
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

    /// <summary>外观覆盖工作副本：保存时才写回 _widget.Style，取消不落盘。</summary>
    private WidgetStyleOverride _workStyle = new();

    /// <summary>每个「外观跟随」行的保存回调：保存时按控件当前状态把覆盖值刷进 _workStyle。</summary>
    private readonly List<Action> _overrideSavers = new();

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

        // ① 外观 · 跟随全局默认：每个实例可逐项「自定义」覆盖；未覆盖项跟随「全局组件默认」改动
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(BuildStyleOverrideSection());

        // ② 特殊设置项：组件自己的内容（应用 / 待办 / 文件列表等），不映射全局默认
        if (widget.Type == "file") BuildFileModeContent(panel);
        else if (widget.Type == "todo") BuildTodoModeContent(panel);
        else BuildAppsModeContent(panel);

        panel.Children.Add(_status);
        Content = new ScrollViewer { Content = panel, MaxHeight = 560 };

        PrimaryButtonClick += (_, _) => HandleSave();

        // 后台扫描本机已安装程序（开始菜单），完成后汇入「从应用库选择」下拉
        _ = LoadInstalledAsync();
    }

    /// <summary>② 特殊设置项 · 应用分组：标题 + 图标尺寸 + 应用列表。</summary>
    private void BuildAppsModeContent(StackPanel panel)
    {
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

        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "图标尺寸" });
        panel.Children.Add(_iconSize);
        panel.Children.Add(new TextBlock { Text = "程序列表" });
        panel.Children.Add(_list);
        panel.Children.Add(actions);
        panel.Children.Add(libRow);
    }

    /// <summary>② 特殊设置项 · 待办面板：标题 + 图标尺寸（条目在面板底部输入维护）。</summary>
    private void BuildTodoModeContent(StackPanel panel)
    {
        PopulateIconSizes();

        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "图标尺寸" });
        panel.Children.Add(_iconSize);
        panel.Children.Add(new TextBlock { Text = "待办条目" });
        panel.Children.Add(new TextBlock
        {
            Text = "待办条目在面板底部直接输入、勾选管理（完成项自动隐藏，记录保留）；这里只调整标题与外观。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
    }

    /// <summary>保存：标题 + 图标尺寸 + 外观覆盖写回内存条目，交给调用方决定落盘时机。
    /// 外观覆盖只保留显式改过的项（跟随全局默认为 null，全部跟随则不写 style）。</summary>
    private void HandleSave()
    {
        foreach (var save in _overrideSavers) save();
        _widget.Title = _title.Text.Trim();
        _widget.IconSpan = (_iconSize.SelectedItem as ComboBoxItem)?.Tag is int span ? span : 0;
        _widget.Style = _workStyle.OverriddenCount > 0 ? _workStyle : null;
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

    // ==================== ① 外观 · 跟随全局默认（逐项覆盖） ====================

    /// <summary>
    /// 外观覆盖区：每项默认「跟随」全局组件默认（设置窗口 → 组件 → 全局组件默认）。
    /// 取消某行「跟随」即该项改由本组件自定义（后续全局默认改动不影响它）；未覆盖项继续跟随全局默认。
    /// 布局上按 Frame / Layout / Cell / Header / Hover 分节，与全局默认页一一对应。
    /// </summary>
    private UIElement BuildStyleOverrideSection()
    {
        _workStyle = _widget.Style ?? new WidgetStyleOverride();
        _overrideSavers.Clear();

        var ov = _workStyle;   // 覆盖工作副本
        var g = _style;        // 全局组件默认（本实例跟随的基准）

        var sp = new StackPanel { Spacing = 10 };
        sp.Children.Add(new TextBlock
        {
            Text = "外观",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        sp.Children.Add(new TextBlock
        {
            Text = "每项默认跟随全局组件默认。要让这个组件在某一项上单独立例，取消该项「跟随」再改值：已覆盖的项不受全局默认以后改动影响，未覆盖的项继续跟着全局默认变。",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12,
        });

        sp.Children.Add(SectionText("分组外观"));
        AddBool(sp, "显示边框", g.Frame.ShowBorder, ov.FrameShowBorder, v => ov.FrameShowBorder = v);
        AddColor(sp, "边框颜色 / 浓度", g.Frame.BorderColor, g.Frame.BorderOpacity, ov.FrameBorderColor, ov.FrameBorderOpacity,
            v => ov.FrameBorderColor = v, v => ov.FrameBorderOpacity = v);
        AddNum(sp, "边框粗细", g.Frame.BorderThickness, ov.FrameBorderThickness, 0, 8, v => ov.FrameBorderThickness = v, 1);
        AddColor(sp, "底色 / 浓度", g.Frame.Background, g.Frame.BackgroundOpacity, ov.FrameBackground, ov.FrameBackgroundOpacity,
            v => ov.FrameBackground = v, v => ov.FrameBackgroundOpacity = v);
        AddBool(sp, "柔光外圈", g.Frame.Glow, ov.FrameGlow, v => ov.FrameGlow = v);
        AddColor(sp, "柔光颜色 / 浓度", g.Frame.GlowColor, g.Frame.GlowOpacity, ov.FrameGlowColor, ov.FrameGlowOpacity,
            v => ov.FrameGlowColor = v, v => ov.FrameGlowOpacity = v);
        AddNum(sp, "柔光粗细", g.Frame.GlowThickness, ov.FrameGlowThickness, 0, 24, v => ov.FrameGlowThickness = v, 1);
        AddBool(sp, "投影（卡片浮起）", g.Frame.Shadow, ov.FrameShadow, v => ov.FrameShadow = v);
        AddInt(sp, "圆角", g.Frame.CornerRadius, ov.FrameCornerRadius, 0, 32, v => ov.FrameCornerRadius = v);

        sp.Children.Add(SectionText("布局边距"));
        AddNum(sp, "外边距（框与框之间）", g.Layout.BoxMargin, ov.LayoutBoxMargin, 0, 40, v => ov.LayoutBoxMargin = v, 1);
        AddNum(sp, "内边距（边框到子格）", g.Layout.BoxPadding, ov.LayoutBoxPadding, 0, 40, v => ov.LayoutBoxPadding = v, 1);
        AddNum(sp, "子组件间隔", g.Layout.CellSpacing, ov.LayoutCellSpacing, 0, 40, v => ov.LayoutCellSpacing = v, 1);

        sp.Children.Add(SectionText("标题栏"));
        AddBool(sp, "显示标题栏", g.Header.Show, ov.HeaderShow, v => ov.HeaderShow = v);
        AddNum(sp, "标题栏高度", g.Header.Height, ov.HeaderHeight, 0, 64, v => ov.HeaderHeight = v, 1);
        AddNum(sp, "标题字号", g.Header.FontSize, ov.HeaderFontSize, 8, 40, v => ov.HeaderFontSize = v, 1);

        sp.Children.Add(SectionText("内部程序外观"));
        AddBool(sp, "内部程序显示边框", g.Cell.ShowBorder, ov.CellShowBorder, v => ov.CellShowBorder = v);
        AddColor(sp, "内部边框 / 浓度", g.Cell.BorderColor, g.Cell.BorderOpacity, ov.CellBorderColor, ov.CellBorderOpacity,
            v => ov.CellBorderColor = v, v => ov.CellBorderOpacity = v);
        AddColor(sp, "内部底色 / 浓度", g.Cell.Background, g.Cell.BackgroundOpacity, ov.CellBackground, ov.CellBackgroundOpacity,
            v => ov.CellBackground = v, v => ov.CellBackgroundOpacity = v);
        AddBool(sp, "显示应用名称", g.Cell.ShowLabel, ov.CellShowLabel, v => ov.CellShowLabel = v);
        AddNum(sp, "名称区高度比例", g.Cell.LabelHeightRatio, ov.CellLabelHeightRatio, 0.1, 0.45, v => ov.CellLabelHeightRatio = v, 0.01);
        AddNum(sp, "名称字号比例", g.Cell.LabelFontRatio, ov.CellLabelFontRatio, 0.2, 0.9, v => ov.CellLabelFontRatio = v, 0.02);
        AddBool(sp, "悬停显示完整名称", g.Cell.HoverTooltip, ov.CellHoverTooltip, v => ov.CellHoverTooltip = v);

        sp.Children.Add(SectionText("悬停与动画"));
        AddBool(sp, "悬停动画", g.Hover.Animation, ov.HoverAnimation, v => ov.HoverAnimation = v);
        AddColor(sp, "悬停边框 / 浓度", g.Hover.BorderColor, g.Hover.BorderOpacity, ov.HoverBorderColor, ov.HoverBorderOpacity,
            v => ov.HoverBorderColor = v, v => ov.HoverBorderOpacity = v);
        AddColor(sp, "悬停底色 / 浓度", g.Hover.Background, g.Hover.BackgroundOpacity, ov.HoverBackground, ov.HoverBackgroundOpacity,
            v => ov.HoverBackground = v, v => ov.HoverBackgroundOpacity = v);

        return sp;
    }

    private static TextBlock SectionText(string text)
        => new() { Text = text, Opacity = 0.9, Margin = new Thickness(0, 6, 0, 0) };

    /// <summary>
    /// 「跟随全局默认」切换框：勾选 = 该项跟随全局默认（后续默认改动自动同步）；
    /// 取消勾选 = 该项本组件自定义（不随全局默认改动）。切换时立即写覆盖工作副本；
    /// 同时登记保存回调，确保只改过值没切开关的行也在保存时落定。
    /// </summary>
    private CheckBox FollowControl(bool custom, Action applyCustom, Action clearCustom)
    {
        var follow = new CheckBox
        {
            Content = "跟随",
            IsChecked = !custom,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        ToolTipService.SetToolTip(follow, "勾选 = 跟随全局组件默认；取消 = 本组件单独设置（不受全局默认以后改动影响）");
        follow.Checked += (_, _) => clearCustom();
        follow.Unchecked += (_, _) => applyCustom();
        _overrideSavers.Add(() => { if (follow.IsChecked == false) applyCustom(); });
        return follow;
    }

    /// <summary>外观一行：标签 + [跟随开关 + 值控件]。左标签右控件，行尾对齐推送值控件。</summary>
    private UIElement OverrideRow(string label, CheckBox follow, UIElement editor)
    {
        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        host.Children.Add(follow);
        host.Children.Add(editor);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetColumn(host, 1);
        grid.Children.Add(host);

        var card = new Border
        {
            Background = UiColor.Brush("#FFFFFF", 0.05),
            BorderBrush = UiColor.Brush("#FFFFFF", 0.07),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 7, 12, 7),
        };
        card.Child = grid;
        return card;
    }

    /// <summary>布尔项覆盖行。</summary>
    private void AddBool(StackPanel target, string label, bool global, bool? ov, Action<bool?> set)
    {
        var custom = ov.HasValue;
        var editor = new CheckBox { Content = "启用", IsChecked = ov ?? global, IsEnabled = custom };
        var follow = FollowControl(custom,
            applyCustom: () => set(editor.IsChecked == true),
            clearCustom: () => set(null));
        target.Children.Add(OverrideRow(label, follow, editor));
    }

    /// <summary>数值项覆盖行（小数）。</summary>
    private void AddNum(StackPanel target, string label, double global, double? ov,
        double min, double max, Action<double?> set, double step)
    {
        var custom = ov.HasValue;
        var editor = new NumberBox { Value = ov ?? global, Minimum = min, Maximum = max, SmallChange = step, Width = 120, IsEnabled = custom };
        var follow = FollowControl(custom,
            applyCustom: () => set(editor.Value),
            clearCustom: () => set(null));
        target.Children.Add(OverrideRow(label, follow, editor));
    }

    /// <summary>整数值覆盖行。NumberBox 的 Value 是 double?，写回时取整。</summary>
    private void AddInt(StackPanel target, string label, int global, int? ov,
        int min, int max, Action<int?> set)
    {
        var custom = ov.HasValue;
        var editor = new NumberBox
        {
            Value = ov ?? global,
            Minimum = min,
            Maximum = max,
            SmallChange = 1,
            Width = 120,
            IsEnabled = custom,
        };
        var follow = FollowControl(custom,
            applyCustom: () => set(double.IsFinite(editor.Value) ? (int)Math.Round(editor.Value) : null),
            clearCustom: () => set(null));
        target.Children.Add(OverrideRow(label, follow, editor));
    }

    /// <summary>颜色 + 浓度覆盖行：色块弹调色盘（含 hex 精确输入），滑块调不透明度；整行编辑在取消「跟随」后可用。</summary>
    private void AddColor(StackPanel target, string label,
        string globalColor, double globalOpacity,
        string? ovColor, double? ovOpacity,
        Action<string?> setColor, Action<double?> setOpacity)
    {
        var custom = ovColor != null || ovOpacity.HasValue;
        var color = ovColor ?? globalColor;
        var opacity = ovOpacity ?? globalOpacity;

        var preview = new Microsoft.UI.Xaml.Shapes.Rectangle
        {
            Width = 28,
            Height = 18,
            RadiusX = 3,
            RadiusY = 3,
            Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(90, 255, 255, 255)),
            StrokeThickness = 1,
        };
        var hex = new TextBlock
        {
            Text = color,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
            MinWidth = 56,
        };
        void Refresh()
        {
            preview.Fill = UiColor.Brush(color, opacity);
            hex.Text = color;
        }

        var colorBtn = new Button
        {
            Content = preview,
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 6, 0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            IsEnabled = custom,
            VerticalAlignment = VerticalAlignment.Center,
        };
        colorBtn.Click += async (_, _) =>
        {
            var picker = new ColorPicker
            {
                Color = UiColor.Parse(color, 1),
                ColorSpectrumShape = ColorSpectrumShape.Ring,
                ColorSpectrumComponents = ColorSpectrumComponents.HueValue,
                IsColorChannelTextInputVisible = true,
                IsHexInputVisible = true,
                IsAlphaEnabled = false,
                IsAlphaSliderVisible = false,
                Width = 380,
            };
            var dlg = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = label,
                Content = picker,
                PrimaryButtonText = "应用",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dlg.ShowAsync() == ContentDialogResult.Primary)
            {
                color = UiColor.ToHex(picker.Color);
                setColor(color);
                Refresh();
            }
        };

        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            StepFrequency = 0.01,
            Value = opacity,
            Width = 130,
            IsEnabled = custom,
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) => { opacity = e.NewValue; setOpacity(opacity); Refresh(); };

        Refresh();

        var editor = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        editor.Children.Add(colorBtn);
        editor.Children.Add(hex);
        editor.Children.Add(slider);

        var follow = FollowControl(custom,
            applyCustom: () => { setColor(color); setOpacity(opacity); },
            clearCustom: () => { setColor(null); setOpacity(null); });
        follow.Checked += (_, _) => { colorBtn.IsEnabled = false; slider.IsEnabled = false; };
        follow.Unchecked += (_, _) => { colorBtn.IsEnabled = true; slider.IsEnabled = true; };

        target.Children.Add(OverrideRow(label, follow, editor));
    }

    // ==================== 文件窗模式 ====================

    /// <summary>② 特殊设置项 · 文件窗：标题、图标尺寸、文件/文件夹列表 + 添加文件 / 添加文件夹 / 移除。</summary>
    private void BuildFileModeContent(StackPanel panel)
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

        panel.Children.Add(new TextBlock { Text = "标题" });
        panel.Children.Add(_title);
        panel.Children.Add(new TextBlock { Text = "图标尺寸" });
        panel.Children.Add(_iconSize);
        panel.Children.Add(new TextBlock { Text = "文件 / 文件夹列表（点按：文件用默认程序打开，文件夹在资源管理器打开该目录）" });
        panel.Children.Add(_list);
        panel.Children.Add(actions);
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
