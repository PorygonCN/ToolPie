using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;
using ToolPie.Core.Update;
using ToolPie.Services;
using VirtualKey = Windows.System.VirtualKey;

namespace ToolPie.Views;

public sealed partial class SettingsWindow
{
    private TextBox _hotkeyBox = null!;
    private NumberBox _borderThicknessBox = null!;
    private NumberBox _cellSizeBox = null!;
    private NumberBox _cornerRadiusBox = null!;
    private NumberBox _animMsBox = null!;
    private NumberBox _glowThicknessBox = null!;
    private NumberBox _boxMarginBox = null!;
    private NumberBox _boxPaddingBox = null!;
    private NumberBox _cellSpacingBox = null!;
    private NumberBox _labelRatioBox = null!;
    private NumberBox _labelFontRatioBox = null!;
    private NumberBox _cellSpanXBox = null!;
    private NumberBox _cellSpanYBox = null!;
    private NumberBox _headerHeightBox = null!;
    private NumberBox _headerFontBox = null!;
    private readonly List<(CheckBox Box, Action<bool> Setter)> _toggles = new();

    /// <summary>一个设置分组：所属大组（程序设置/组件设置）+ 左侧菜单标题 + 对应的设置内容页。</summary>
    private sealed record SettingsSection(string Group, string Title, UIElement Page);

    /// <summary>把原「设置」单页按主题拆成若干分组页，供左侧菜单聚合。</summary>
    private List<SettingsSection> BuildSettingsSections()
    {
        _toggles.Clear();   // 恢复默认后整页重建：清空旧开关注册，避免重复收集
        var o = _cfg.Window.Overlay;
        var w = _cfg.Widget;
        var sections = new List<SettingsSection>();

        // ---- 面板外观：主题 + 背景(色/图) + 毛玻璃 + 网格线 + 画布 ----
        {
            var stack = NewStack();
            stack.Children.Add(Hint("保存后即时生效（配置热加载），无需重启。"));

            stack.Children.Add(Section("界面主题"));
            stack.Children.Add(ChoiceBlock("界面主题（overlay 与设置窗口的明暗风格）",
                new[] { "深色", "浅色", "跟随系统" },
                _cfg.Window.Theme switch { "light" => 1, "system" => 2, _ => 0 },
                i => { _cfg.Window.Theme = i switch { 1 => "light", 2 => "system", _ => "dark" }; SetStatus("主题已改（设置窗口固定深色，overlay 本体保存后生效）"); }));

            // 背景：先色、再图，各自接不透明度（透明度始终生效，不再随毛玻璃开关强制实心）
            stack.Children.Add(Section("背景"));
            stack.Children.Add(ColorOnlyRow("背景色", () => o.Background, v => o.Background = v));
            stack.Children.Add(SliderRow("背景色不透明度", o.BackgroundOpacity, 1, v => o.BackgroundOpacity = v));
            stack.Children.Add(Hint("0 = 全透明（直接看到窗后桌面/游戏），1 = 纯色不透明；毛玻璃关闭时按此值锐利直透窗外（不模糊），开启时叠加在磨砂材质上。"));
            // 晕影按「背景色」向边缘加深，属底色一组，紧随其后便于调色
            stack.Children.Add(Check("边缘晕影（中心通透、四周渐深）", o.Vignette, v => o.Vignette = v));
            stack.Children.Add(SliderRow("晕影强度（边缘向背景色加深的浓度）", o.VignetteStrength, 1, v => o.VignetteStrength = v));
            stack.Children.Add(ImagePathRow("背景图", o.BackgroundImage, v => o.BackgroundImage = v));
            stack.Children.Add(SliderRow("背景图不透明度", o.BackgroundImageOpacity, 1, v => o.BackgroundImageOpacity = v));

            stack.Children.Add(Section("毛玻璃（背景透出）"));
            stack.Children.Add(Check("启用毛玻璃（磨砂）", o.Acrylic, v => o.Acrylic = v));
            stack.Children.Add(ColorOnlyRow("毛玻璃色调", () => o.AcrylicTint, v => o.AcrylicTint = v));
            stack.Children.Add(Hint("开启 = 磨砂透出桌面（色调生效）；\n关闭 = 锐利直透：不模糊，按「背景色不透明度」直接显示窗后的桌面 / 游戏（0 全透、1 实心面板）——只有想要磨砂质感才开。"));

            stack.Children.Add(Section("网格线"));
            stack.Children.Add(Check("显示网格线", o.ShowGridLines, v => o.ShowGridLines = v));
            stack.Children.Add(ColorRow("网格线颜色 / 浓度", () => o.GridLineColor, v => o.GridLineColor = v,
                () => o.GridLineOpacity, v => o.GridLineOpacity = v));

            stack.Children.Add(Section("画布"));
            _cellSizeBox = new NumberBox { Value = _cfg.Window.Canvas.CellSize, Minimum = 40, Maximum = 400, SmallChange = 8, };
            stack.Children.Add(Row("格子边长", _cellSizeBox));
            stack.Children.Add(Hint("「格子边长」= 每个网格格的边长（像素），是网格的唯一锚点：组件尺寸、组内图标都以格为单位。实际列数/行数由程序按画布尺寸反推（FHD≈12 列、4K≈24 列，格子在任意屏幕分辨率下视觉大小一致），无需也不能手工设置。"));

            sections.Add(new("程序设置", "面板外观", Page(stack)));
        }

        // ---- 交互行为：热键 + 呈现/关闭/置顶/焦点 ----
        {
            var stack = NewStack();
            stack.Children.Add(Hint("保存后即时生效（配置热加载），无需重启。"));

            stack.Children.Add(Section("启动"));
            stack.Children.Add(Check("开机时自动启动 ToolPie", _cfg.Window.Behavior.AutoStart, v => _cfg.Window.Behavior.AutoStart = v));
            stack.Children.Add(Hint("写入当前用户的启动项（注册表）；托盘图标右键菜单可快捷开/关，两端状态始终一致。"));

            stack.Children.Add(Section("热键"));
            _hotkeyBox = new TextBox { Text = _cfg.Window.Hotkey.Primary, Width = 240 };
            _hotkeyBox.KeyDown += OnHotkeyKeyDown;
            stack.Children.Add(Row("主唤起键（点击后直接按下组合键即可录入）", _hotkeyBox));
            stack.Children.Add(Hint("保存后前台实例会立即按新值重新注册（无需重启）。"));

            stack.Children.Add(Section("呈现方式"));
            stack.Children.Add(ChoiceBlock("overlay 呈现方式",
                new[] { "全屏", "无边框窗口", "窗口" },
                _cfg.Window.WindowMode switch { "borderless" => 1, "windowed" => 2, _ => 0 },
                i => _cfg.Window.WindowMode = i switch { 1 => "borderless", 2 => "windowed", _ => "fullscreen" }));
            // 独占全屏是「呈现方式」的延伸（主层全屏还是置顶覆盖），紧随其后
            stack.Children.Add(Check("F11 式独占全屏（取消勾选则回到置顶覆盖）", _cfg.Window.Behavior.FullscreenMode == "exclusive",
                v => _cfg.Window.Behavior.FullscreenMode = v ? "exclusive" : "topmost"));

            stack.Children.Add(Section("关闭行为"));
            stack.Children.Add(Check("点空白处关闭面板", _cfg.Window.Behavior.CloseOnBlankClick, v => _cfg.Window.Behavior.CloseOnBlankClick = v));
            stack.Children.Add(Check("按 Esc 关闭面板", _cfg.Window.Behavior.CloseOnEscape, v => _cfg.Window.Behavior.CloseOnEscape = v));
            stack.Children.Add(Check("再次按热键关闭面板", _cfg.Window.Behavior.ToggleOnHotkey, v => _cfg.Window.Behavior.ToggleOnHotkey = v));
            stack.Children.Add(Check("失去焦点自动关闭", _cfg.Window.Behavior.CloseOnFocusLost, v => _cfg.Window.Behavior.CloseOnFocusLost = v));
            stack.Children.Add(Check("启动应用后关闭面板", _cfg.Window.Behavior.CloseAfterLaunch, v => _cfg.Window.Behavior.CloseAfterLaunch = v));

            stack.Children.Add(Section("置顶与焦点"));
            stack.Children.Add(Check("每次唤出时提升到最前一次", _cfg.Window.Behavior.TopmostOnShow, v => _cfg.Window.Behavior.TopmostOnShow = v));
            stack.Children.Add(Check("抵抗全屏应用抢占置顶（可能闪烁）", _cfg.Window.Behavior.ResistFullscreenApps, v => _cfg.Window.Behavior.ResistFullscreenApps = v));
            stack.Children.Add(Check("启动应用后尝试把焦点交给新应用", _cfg.Window.Behavior.FocusTargetAfterLaunch, v => _cfg.Window.Behavior.FocusTargetAfterLaunch = v));

            stack.Children.Add(Hint("改动即时写入内存，在右下角「保存」时落到 toolpie.json；保存后无需重启。"));

            sections.Add(new("程序设置", "交互行为", Page(stack)));
        }

        // ---- 关于（程序设置里放最下面）----
        {
            var stack = NewStack();
            var u = _cfg.Window.Update;
            stack.Children.Add(new TextBlock
            {
                Text = $"ToolPie v{AppInfo.Version}",
                Opacity = 0.9,
                TextWrapping = TextWrapping.Wrap,
            });

            stack.Children.Add(Section("更新"));
            stack.Children.Add(Check("启动时自动检查更新", u.CheckOnStartup, v => u.CheckOnStartup = v));
            stack.Children.Add(ChoiceBlock("发现新版本时",
                new[] { "仅提醒：弹通知，点击跳转 GitHub 发布页", "自动下载并更新（下载校验后自动重启）" },
                u.Mode == "auto" ? 1 : 0,
                i => u.Mode = i == 1 ? "auto" : "notify"));
            stack.Children.Add(Hint("更新下载自 GitHub（api.github.com / github.com）。自动模式下载完整单文件 ToolPie.exe 并替换，需要联网。"));

            var checkRow = new Grid();
            checkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            checkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var checkBtn = new Button { Content = "立即检查更新" };
            checkBtn.Click += async (_, _) => await CheckUpdateNowAsync();
            checkRow.Children.Add(new TextBlock
            {
                Text = "核对最新版（当前 v" + AppInfo.Version + "）",
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.8,
            });
            Grid.SetColumn(checkBtn, 1);
            checkRow.Children.Add(checkBtn);
            stack.Children.Add(CardRow(checkRow));

            stack.Children.Add(Check("右下角显示版本号（判断是否最新发布用）", o.ShowVersion, v => o.ShowVersion = v));
            stack.Children.Add(Hint("配置：" + Path.Combine(AppPaths.ConfigDir, "toolpie.json") + "（改完保存即热生效）\n日志：" +
                Path.Combine(AppPaths.LogsDir, "toolpie-YYYYMMDD.log") + "\n图标缓存：" + AppPaths.IconsDir));

            sections.Add(new("程序设置", "关于", Page(stack)));
        }

        // ---- 组件：全局组件默认（三组件共用外观：分组 / 布局 / 内部程序 / 标题栏 / 悬停）----
        {
            var stack = NewStack();
            stack.Children.Add(Hint("全局组件默认：分组 / 待办 / 文件窗三组件未单独覆盖的项都跟随这份默认。改完保存即热生效；某组件想例外，到对应「具体设置 → 编辑组件」里逐项勾选「自定义」覆盖。"));

            stack.Children.Add(Section("分组外观"));
            stack.Children.Add(Check("分组显示边框", w.Frame.ShowBorder, v => w.Frame.ShowBorder = v));
            stack.Children.Add(ColorRow("分组边框 / 浓度", () => w.Frame.BorderColor, v => w.Frame.BorderColor = v,
                () => w.Frame.BorderOpacity, v => w.Frame.BorderOpacity = v));
            stack.Children.Add(ColorRow("分组底色 / 浓度", () => w.Frame.Background, v => w.Frame.Background = v,
                () => w.Frame.BackgroundOpacity, v => w.Frame.BackgroundOpacity = v));
            stack.Children.Add(Check("柔光外圈（把硬边框化成软边）", w.Frame.Glow, v => w.Frame.Glow = v));
            stack.Children.Add(ColorRow("柔光颜色 / 浓度", () => w.Frame.GlowColor, v => w.Frame.GlowColor = v,
                () => w.Frame.GlowOpacity, v => w.Frame.GlowOpacity = v));
            stack.Children.Add(Check("分组投影（卡片浮起的柔和阴影）", w.Frame.Shadow, v => w.Frame.Shadow = v));
            _borderThicknessBox = new NumberBox { Value = w.Frame.BorderThickness, Minimum = 0, Maximum = 8, SmallChange = 1 };
            _cornerRadiusBox = new NumberBox { Value = w.Frame.CornerRadius, Minimum = 0, Maximum = 32, SmallChange = 1 };
            _glowThicknessBox = new NumberBox { Value = w.Frame.GlowThickness, Minimum = 0, Maximum = 24, SmallChange = 1 };
            stack.Children.Add(Row("边框粗细 / 圆角（分组与内部格共用）", Two(_borderThicknessBox, _cornerRadiusBox)));
            stack.Children.Add(Row("柔光粗细", _glowThicknessBox));

            stack.Children.Add(Section("布局边距"));
            _boxMarginBox = new NumberBox { Value = w.Layout.BoxMargin, Minimum = 0, Maximum = 40, SmallChange = 1 };
            _boxPaddingBox = new NumberBox { Value = w.Layout.BoxPadding, Minimum = 0, Maximum = 40, SmallChange = 1 };
            _cellSpacingBox = new NumberBox { Value = w.Layout.CellSpacing, Minimum = 0, Maximum = 40, SmallChange = 1 };
            stack.Children.Add(Row("分组外边距（框与框之间）", _boxMarginBox));
            stack.Children.Add(Row("分组内边距（边框到子格）", _boxPaddingBox));
            stack.Children.Add(Row("子组件间隔", _cellSpacingBox));

            stack.Children.Add(Section("标题栏"));
            stack.Children.Add(Check("显示标题栏（标题 + 设置按钮）", w.Header.Show, v => w.Header.Show = v));
            _headerHeightBox = new NumberBox { Value = w.Header.Height, Minimum = 0, Maximum = 64, SmallChange = 1 };
            _headerFontBox = new NumberBox { Value = w.Header.FontSize, Minimum = 8, Maximum = 40, SmallChange = 1 };
            stack.Children.Add(Row("标题栏高度（像素）", _headerHeightBox));
            stack.Children.Add(Row("标题字号", _headerFontBox));

            stack.Children.Add(Section("内部程序外观"));
            stack.Children.Add(Check("内部程序显示边框", w.Cell.ShowBorder, v => w.Cell.ShowBorder = v));
            stack.Children.Add(Check("显示应用名称（关闭则图标占满整格）", w.Cell.ShowLabel, v => w.Cell.ShowLabel = v));
            stack.Children.Add(Check("悬停显示完整名称", w.Cell.HoverTooltip, v => w.Cell.HoverTooltip = v));
            _labelRatioBox = new NumberBox { Value = w.Cell.LabelHeightRatio, Minimum = 0.1, Maximum = 0.45, SmallChange = 0.01 };
            stack.Children.Add(Row("名称区高度比例（占格子高度）", _labelRatioBox));
            _labelFontRatioBox = new NumberBox { Value = w.Cell.LabelFontRatio, Minimum = 0.2, Maximum = 0.9, SmallChange = 0.02 };
            stack.Children.Add(Row("名称字号比例（占名称区高度）", _labelFontRatioBox));
            _cellSpanXBox = new NumberBox { Value = w.Cell.SpanX, Minimum = 1, Maximum = 8, SmallChange = 1 };
            _cellSpanYBox = new NumberBox { Value = w.Cell.SpanY, Minimum = 1, Maximum = 8, SmallChange = 1 };
            stack.Children.Add(Row("图标默认占几格（宽 × 高；单个分组可在 overlay 中覆盖）", Two(_cellSpanXBox, _cellSpanYBox)));
            stack.Children.Add(Hint("图标像素 = 格子边长 × 占格数，跟随「格子边长」缩放、与分组框大小无关；拉大分组只会多放图标，不会把图标撑大。图标放不下时会按框内空间等比收缩。"));
            stack.Children.Add(ColorRow("内部程序边框 / 浓度", () => w.Cell.BorderColor, v => w.Cell.BorderColor = v,
                () => w.Cell.BorderOpacity, v => w.Cell.BorderOpacity = v));
            stack.Children.Add(ColorRow("内部程序底色 / 浓度", () => w.Cell.Background, v => w.Cell.Background = v,
                () => w.Cell.BackgroundOpacity, v => w.Cell.BackgroundOpacity = v));

            stack.Children.Add(Section("悬停与动画"));
            stack.Children.Add(Check("悬停动画", w.Hover.Animation, v => w.Hover.Animation = v));
            stack.Children.Add(ColorRow("悬停边框 / 浓度", () => w.Hover.BorderColor, v => w.Hover.BorderColor = v,
                () => w.Hover.BorderOpacity, v => w.Hover.BorderOpacity = v));
            stack.Children.Add(ColorRow("悬停底色 / 浓度", () => w.Hover.Background, v => w.Hover.Background = v,
                () => w.Hover.BackgroundOpacity, v => w.Hover.BackgroundOpacity = v));
            _animMsBox = new NumberBox { Value = o.AnimationMs, Minimum = 0, Maximum = 1000, SmallChange = 50 };
            stack.Children.Add(Row("面板动画时长（毫秒）", _animMsBox));

            sections.Add(new("组件设置", "全局组件默认", Page(stack)));
        }

        return sections;
    }

    private static StackPanel NewStack() => new() { Spacing = 8 };

    // Margin 右 0：让 ScrollViewer 贴住内衬右缘，浮动滚动条落在最右；
    // 内容右侧空出 14px 滚动条专属位置，文字不压滚动条
    private static UIElement Page(StackPanel stack) => new ScrollViewer
    {
        Margin = new Thickness(12, 12, 0, 12),
        Padding = new Thickness(0, 0, 14, 0),
        Content = stack,
    };

    private static TextBlock Section(string text)
        => new() { Text = text, Margin = new Thickness(0, 12, 0, 0), Opacity = 0.9 };

    /// <summary>浅色小字说明（设置项下的提示文本）。</summary>
    private static TextBlock Hint(string text)
        => new() { Text = text, FontSize = 12, Opacity = 0.55, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

    /// <summary>设置项卡片背景条：每个选项行整体垫一层浅色底 + 细描边圆角，
    /// 让「选项名 + 值控件」成组、各行纵向对齐（设置窗口固定深色，用低透明白条即可）。</summary>
    private static UIElement CardRow(UIElement content)
    {
        var card = new Border
        {
            Background = UiColor.Brush("#FFFFFF", 0.05),
            BorderBrush = UiColor.Brush("#FFFFFF", 0.07),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 9, 12, 9),
        };
        card.Child = content;
        return card;
    }

    private static UIElement Row(string label, FrameworkElement input)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        return CardRow(grid);
    }

    /// <summary>单选设置块：文字说明 + RadioButtons，选中即回调索引（立即写配置）。</summary>
    private UIElement ChoiceBlock(string label, string[] items, int selected, Action<int> setter)
    {
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(new TextBlock { Text = label });
        var rb = new RadioButtons
        {
            ItemsSource = items.ToList<object>(),
            SelectedIndex = selected < 0 || selected >= items.Length ? 0 : selected,
        };
        rb.SelectionChanged += (_, _) =>
        {
            var i = rb.SelectedIndex;
            if (i >= 0 && i < items.Length) setter(i);
        };
        sp.Children.Add(rb);
        return CardRow(sp);
    }

    private UIElement Check(string label, bool current, Action<bool> setter)
    {
        var box = new CheckBox { Content = label, IsChecked = current };
        _toggles.Add((box, setter));
        return CardRow(box);
    }

    /// <summary>颜色 + 浓度一行：点色块弹调色盘取色（含 hex 精确输入），滑块调不透明度。</summary>
    private UIElement ColorRow(
        string label,
        Func<string> getColor, Action<string> setColor,
        Func<double> getOpacity, Action<double> setOpacity)
    {
        var preview = new Microsoft.UI.Xaml.Shapes.Rectangle
        {
            Width = 28, Height = 18, RadiusX = 3, RadiusY = 3,
            Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(90, 255, 255, 255)),
            StrokeThickness = 1,
        };
        var hexText = new TextBlock
        {
            Text = getColor(),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
            MinWidth = 60,
        };
        void Refresh()
        {
            preview.Fill = UiColor.Brush(getColor(), getOpacity());
            hexText.Text = getColor();
        }

        var button = new Button
        {
            Content = preview,
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 10, 0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
        };
        button.Click += async (_, _) =>
        {
            var picker = new ColorPicker
            {
                Color = UiColor.Parse(getColor(), 1),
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
                XamlRoot = Content.XamlRoot,
                Title = label,
                Content = picker,
                PrimaryButtonText = "应用",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dlg.ShowAsync() == ContentDialogResult.Primary)
            {
                setColor(UiColor.ToHex(picker.Color));
                Refresh();
            }
        };

        var slider = new Slider
        {
            Minimum = 0, Maximum = 1, StepFrequency = 0.01,
            Value = getOpacity(), Width = 170,
        };
        slider.ValueChanged += (_, e) => { setOpacity(e.NewValue); Refresh(); };

        Refresh();

        var host = new StackPanel { Orientation = Orientation.Horizontal };
        host.Children.Add(button);
        host.Children.Add(hexText);
        host.Children.Add(slider);

        return Row(label, host);
    }

    /// <summary>纯颜色选择行（不透明度单独走滑块）：点色块弹调色盘取色。</summary>
    private UIElement ColorOnlyRow(string label, Func<string> getColor, Action<string> setColor)
    {
        var preview = new Microsoft.UI.Xaml.Shapes.Rectangle
        {
            Width = 28, Height = 18, RadiusX = 3, RadiusY = 3,
            Stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(90, 255, 255, 255)),
            StrokeThickness = 1,
        };
        var hexText = new TextBlock
        {
            Text = getColor(),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
            MinWidth = 60,
        };
        void Refresh()
        {
            preview.Fill = UiColor.Brush(getColor(), 1);
            hexText.Text = getColor();
        }

        var button = new Button
        {
            Content = preview,
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 10, 0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
        };
        button.Click += async (_, _) =>
        {
            var picker = new ColorPicker
            {
                Color = UiColor.Parse(getColor(), 1),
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
                XamlRoot = Content.XamlRoot,
                Title = label,
                Content = picker,
                PrimaryButtonText = "应用",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dlg.ShowAsync() == ContentDialogResult.Primary)
            {
                setColor(UiColor.ToHex(picker.Color));
                Refresh();
            }
        };

        Refresh();

        var host = new StackPanel { Orientation = Orientation.Horizontal };
        host.Children.Add(button);
        host.Children.Add(hexText);

        return Row(label, host);
    }

    /// <summary>背景图选择行：只读路径框 + 「选择…」 + 「清除」。
    /// FileOpenPicker 完成回调不保证回 UI 线程（项目实测会落线程池），改动必须排回 UI 线程。</summary>
    private UIElement ImagePathRow(string label, string path, Action<string> setPath)
    {
        var box = new TextBox { Text = path, IsReadOnly = true, Width = 210, TextWrapping = TextWrapping.NoWrap };

        var pickBtn = new Button { Content = "选择…" };
        pickBtn.Click += async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List,
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
            };
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif" })
                picker.FileTypeFilter.Add(ext);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);

            var file = await picker.PickSingleFileAsync();
            if (file == null) return;

            void Commit()
            {
                setPath(file.Path);
                box.Text = file.Path;
            }
            if (_uiQueue.HasThreadAccess) Commit();
            else _uiQueue.TryEnqueue(Commit);
        };

        var clearBtn = new Button { Content = "清除" };
        clearBtn.Click += (_, _) =>
        {
            setPath("");
            box.Text = "";
        };

        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        host.Children.Add(box);
        host.Children.Add(pickBtn);
        host.Children.Add(clearBtn);

        return Row(label, host);
    }

    private static UIElement SliderRow(string label, double value, double max, Action<double> setter)
    {
        var slider = new Slider { Minimum = 0, Maximum = max, StepFrequency = 0.01, Value = value, Width = 220 };
        slider.ValueChanged += (_, e) => setter(e.NewValue);
        return Row(label, slider);
    }

    private static StackPanel Two(FrameworkElement a, FrameworkElement b)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        sp.Children.Add(a);
        sp.Children.Add(b);
        return sp;
    }

    private void OnHotkeyKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var key = e.Key;
        if (key is VirtualKey.Shift or VirtualKey.Control or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
            return;

        var parts = new List<string>();
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) parts.Add("Win");
        if (IsDown(VirtualKey.Control)) parts.Add("Ctrl");
        if (IsDown(VirtualKey.Menu)) parts.Add("Alt");
        if (IsDown(VirtualKey.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());

        _hotkeyBox.Text = string.Join("+", parts);
        e.Handled = true;
    }

    private static bool IsDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void SaveWindowConfig()
    {
        _cfg.Window.Hotkey.Primary = _HotkeyText();
        _cfg.Window.Canvas.CellSize = (int)_cellSizeBox.Value;

        _cfg.Widget.Frame.BorderThickness = _borderThicknessBox.Value;
        _cfg.Widget.Frame.CornerRadius = (int)_cornerRadiusBox.Value;
        _cfg.Widget.Frame.GlowThickness = _glowThicknessBox.Value;
        _cfg.Widget.Layout.BoxMargin = _boxMarginBox.Value;
        _cfg.Widget.Layout.BoxPadding = _boxPaddingBox.Value;
        _cfg.Widget.Layout.CellSpacing = _cellSpacingBox.Value;
        _cfg.Widget.Header.Height = _headerHeightBox.Value;
        _cfg.Widget.Header.FontSize = _headerFontBox.Value;
        _cfg.Widget.Cell.LabelHeightRatio = _labelRatioBox.Value;
        _cfg.Widget.Cell.LabelFontRatio = _labelFontRatioBox.Value;
        _cfg.Widget.Cell.SpanX = _cellSpanXBox.Value;
        _cfg.Widget.Cell.SpanY = _cellSpanYBox.Value;
        _cfg.Window.Overlay.AnimationMs = (int)_animMsBox.Value;

        foreach (var (box, setter) in _toggles)
            setter(box.IsChecked ?? false);

        // 落盘统一由「保存」→ ConfigService.SaveAll 写入 toolpie.json
        SetStatus("设置已收集，点击右下角「保存」写入 toolpie.json");
    }

    private string _HotkeyText() => _hotkeyBox.Text;

    /// <summary>「立即检查更新」：弹结果对话框；自动模式下确认后直接下载并重启。</summary>
    private async Task CheckUpdateNowAsync()
    {
        try
        {
            SetStatus("正在检查更新…");
            var info = await UpdateService.FetchLatestAsync();
            var current = Version.TryParse(AppInfo.Version, out var cv) ? cv : new Version(0, 0, 0);

            if (info == null || !UpdateCheck.IsNewer(info, current))
            {
                SetStatus($"已是最新版本（v{AppInfo.Version}）");
                return;
            }

            SetStatus($"发现新版本 {info.Tag}（当前 v{AppInfo.Version}）");
            Log.Info($"update check (manual): {info.Tag} available");

            if (_cfg.Window.Update.Mode == "auto")
            {
                var confirm = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = "发现新版本 " + info.Tag,
                    Content = $"当前版本 v{AppInfo.Version}。将下载最新版并自动重启。",
                    PrimaryButtonText = "立即更新",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Primary,
                };
                if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

                SetStatus("正在下载更新…");
                var tmp = Path.Combine(Path.GetTempPath(), "ToolPie-update");
                var newExe = await UpdateService.DownloadAssetAsync(info, tmp);
                if (newExe == null)
                {
                    SetStatus("更新下载失败，请到 GitHub 发布页手动下载");
                    Log.Error("manual update download failed");
                    return;
                }
                UpdateService.LaunchUpdater(newExe, StartupService.StartupTargetPath());
                Log.Info("manual update: updater launched, exiting");
                Environment.Exit(0);
                return;
            }

            var ask = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = "发现新版本 " + info.Tag,
                Content = $"当前版本 v{AppInfo.Version}。点击「前往发布页」在浏览器中查看并下载更新。",
                PrimaryButtonText = "前往发布页",
                CloseButtonText = "忽略",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return;

            try
            {
                Process.Start(new ProcessStartInfo(info.ReleaseUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error("open release page failed: " + ex.Message);
                SetStatus("打开发布页失败：" + ex.Message);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("update check (manual) failed: " + ex.Message);
            SetStatus("检查更新失败：" + ex.Message);
        }
    }
}