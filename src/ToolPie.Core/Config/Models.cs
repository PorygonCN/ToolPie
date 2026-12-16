using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ToolPie.Config;

public sealed class HotkeyConfig
{
    public string Primary { get; set; } = "Win+Alt+Space";
    public string? Backup { get; set; }
}

public sealed class CanvasConfig
{
    /// <summary>网格列数，格子边长由屏幕宽除以它得出。</summary>
    public int Columns { get; set; } = 12;

    /// <summary>格子最小边长（有效像素），装不下时自动减列。</summary>
    public int CellMinSize { get; set; } = 120;

    /// <summary>可用区域来源：monitor（整屏）或 workArea（避开任务栏）。</summary>
    public string BoundsSource { get; set; } = "monitor";

    /// <summary>铺不满的余量如何分配：center / top / left。</summary>
    public string PaddingMode { get; set; } = "center";
}

public sealed class OverlayConfig
{
    public bool Acrylic { get; set; } = true;

    /// <summary>雾面玻璃的色调：冷蓝玻璃，避免纯黑偏"实"。</summary>
    public string AcrylicTint { get; set; } = "#1C2635";

    /// <summary>雾面浓度：越低越透（能看见桌面），0.66 兼顾对比度与通透感。</summary>
    public double AcrylicOpacity { get; set; } = 0.66;

    /// <summary>毛玻璃亮度层（磨砂泛白层）浓度：越低看得越清晰越透。仅「启用毛玻璃」时生效；
    /// 关闭毛玻璃 = 零色调零亮度纯直透（见 TunableAcrylicBackdrop），此为叠加模糊的唯一开关。</summary>
    public double AcrylicLuminosity { get; set; } = 0.28;

    /// <summary>已弃用：直透模式不再走整体透明度（实测 WinUI3 分层窗口整窗黑屏），现改走
    /// 零色调零亮度的磨砂「近直透」（见 OverlayWindow.EnsureBackdrop）。此字段仅保留兼容旧存档，不再参与渲染。</summary>
    public double PlainOpacity { get; set; } = 0.55;

    /// <summary>毛玻璃之上的面板底色（十六进制 #RRGGBB）。</summary>
    public string Background { get; set; } = "#0C1320";

    /// <summary>底色不透明度：0=完全透明（只剩毛玻璃），1=纯色不透明。</summary>
    public double BackgroundOpacity { get; set; } = 0.20;

    public string GridLineColor { get; set; } = "#88A7D6";

    /// <summary>网格线不透明度（仅 ShowGridLines 打开时可见）。</summary>
    public double GridLineOpacity { get; set; } = 0.07;

    /// <summary>边缘晕影：中心保持通透、四周渐深，避免整屏是一块死板的平色。</summary>
    public bool Vignette { get; set; } = true;

    /// <summary>晕影强度：在最边缘额外叠加的底色浓度。</summary>
    public double VignetteStrength { get; set; } = 0.35;

    public bool ShowGridLines { get; set; }

    /// <summary>右下角显示版本号（作为比对是否最新发布的依据）。</summary>
    public bool ShowVersion { get; set; } = true;

    public int AnimationMs { get; set; } = 200;
}

/// <summary>分组外观：边框、底色、柔光、圆角。</summary>
public sealed class WidgetFrameStyle
{
    public bool ShowBorder { get; set; } = true;
    public string BorderColor { get; set; } = "#B7CBF0";   // 发丝级浅钢蓝描边：比色块描边更"设计感"
    public double BorderOpacity { get; set; } = 0.16;
    public double BorderThickness { get; set; } = 1;
    public string Background { get; set; } = "#101A2C";    // 更实的深海军底：卡片有存在感而非漂浮半透明
    public double BackgroundOpacity { get; set; } = 0.62;

    /// <summary>柔光外圈：在实线边框外再套一层很淡的粗边，把锐利的硬线化成软边。
    /// 已退居兜底视觉（投影失效时的柔和边缘）。</summary>
    public bool Glow { get; set; } = true;
    public string GlowColor { get; set; } = "#5C7FB2";
    public double GlowOpacity { get; set; } = 0.06;
    public double GlowThickness { get; set; } = 3;

    /// <summary>真实投影：ThemeShadow 把卡片"浮"起（需画布表面作接收者），
    /// 与柔光不同，它给的是自下而上的柔和离焦阴影，是卡片层级感的主要来源。</summary>
    public bool Shadow { get; set; } = true;

    /// <summary>圆角（分组与内部程序格共用）：收紧到 12，阶梯圆角比统一大圆角更精致。</summary>
    public int CornerRadius { get; set; } = 12;
}

/// <summary>布局边距：分组内外的空隙。</summary>
public sealed class WidgetLayoutStyle
{
    /// <summary>分组外边距：相邻框之间留出的空隙（每侧取一半）。</summary>
    public double BoxMargin { get; set; } = 8;

    /// <summary>分组内边距：边框到内部应用格的距离。</summary>
    public double BoxPadding { get; set; } = 8;

    /// <summary>内部应用格之间的间隔。</summary>
    public double CellSpacing { get; set; } = 8;
}

/// <summary>内部程序：框里每一个应用格的外观、名称、占格。</summary>
public sealed class WidgetCellStyle
{
    public bool ShowBorder { get; set; } = true;          // 程序瓷片带发丝边框：每个 app 是明确的"片"
    public string BorderColor { get; set; } = "#E8F0FF";
    public double BorderOpacity { get; set; } = 0.10;
    public string Background { get; set; } = "#FFFFFF";   // 浅色瓷片：比卡片底更亮一线，浮在深底上
    public double BackgroundOpacity { get; set; } = 0.07;

    /// <summary>是否在图标下方显示应用名称；关闭则图标占满整格。</summary>
    public bool ShowLabel { get; set; } = true;

    /// <summary>名称区高度 = 组件高度 × 该比例（随组件高度等比缩放）。</summary>
    public double LabelHeightRatio { get; set; } = 0.24;

    /// <summary>名称字号 = 名称区高度 × 该比例（行高恒等于名称区高度，保证单行不溢出）。</summary>
    public double LabelFontRatio { get; set; } = 0.62;

    /// <summary>悬停时用提示浮层补全被省略的名称。</summary>
    public bool HoverTooltip { get; set; } = true;

    /// <summary>单个应用格横向占几格：1=与格子等大，2=横向占两格（组件随之变大）。</summary>
    public double SpanX { get; set; } = 1;

    /// <summary>单个应用格纵向占几格。</summary>
    public double SpanY { get; set; } = 1;
}

/// <summary>分组 header（标题栏）。</summary>
public sealed class WidgetHeaderStyle
{
    /// <summary>是否显示分组 header（标题 + 设置按钮）。</summary>
    public bool Show { get; set; } = true;

    /// <summary>header 高度（像素）：放高一点给标题留出呼吸感。</summary>
    public double Height { get; set; } = 34;

    /// <summary>header 标题字号。</summary>
    public double FontSize { get; set; } = 15;
}

/// <summary>悬停（hover）反馈。</summary>
public sealed class WidgetHoverStyle
{
    public bool Animation { get; set; } = true;
    public double Scale { get; set; } = 1.05;
    public string BorderColor { get; set; } = "#5B9CFF";  // 精炼强调蓝：悬停只亮一圈描边，不炸色
    public double BorderOpacity { get; set; } = 0.70;
    public string Background { get; set; } = "#FFFFFF";   // 悬停瓷片更亮一层：聚光灯效果
    public double BackgroundOpacity { get; set; } = 0.12;
}

/// <summary>分组组件样式：分组与设置窗口「分组样式」页的 Section 一一对应。</summary>
public sealed class WidgetStyleConfig
{
    /// <summary>分组外观：边框、底色、柔光、圆角。</summary>
    public WidgetFrameStyle Frame { get; set; } = new();

    /// <summary>布局边距：分组内外的空隙。</summary>
    public WidgetLayoutStyle Layout { get; set; } = new();

    /// <summary>内部程序：框里每一个应用格的外观、名称、占格。</summary>
    public WidgetCellStyle Cell { get; set; } = new();

    /// <summary>分组 header（标题栏）。</summary>
    public WidgetHeaderStyle Header { get; set; } = new();

    /// <summary>悬停（hover）反馈。</summary>
    public WidgetHoverStyle Hover { get; set; } = new();

    /// <summary>计算某分组的实际图标占格数（IconSpan>0 时覆盖全局值）。</summary>
    public (int x, int y) IconSpanFor(WidgetInstance widget)
    {
        var span = Math.Max(0, widget.IconSpan);
        if (span > 0) return (span, span);
        return (Math.Max(1, (int)Math.Round(Cell.SpanX)), Math.Max(1, (int)Math.Round(Cell.SpanY)));
    }

    // ---- 旧平铺字段的只读兼容转发（[JsonIgnore]：不参与 JSON 序列化）----
    // JSON 与设置窗口统一走 Frame/Layout/Cell/Header/Hover 分层结构；
    // 渲染/编辑代码仍可按旧字段名读取，避免在几十处引用点做机械化替换。

    [JsonIgnore] public bool ShowBorder { get => Frame.ShowBorder; set => Frame.ShowBorder = value; }
    [JsonIgnore] public string BorderColor { get => Frame.BorderColor; set => Frame.BorderColor = value; }
    [JsonIgnore] public double BorderOpacity { get => Frame.BorderOpacity; set => Frame.BorderOpacity = value; }
    [JsonIgnore] public double BorderThickness { get => Frame.BorderThickness; set => Frame.BorderThickness = value; }
    [JsonIgnore] public string Background { get => Frame.Background; set => Frame.Background = value; }
    [JsonIgnore] public double BackgroundOpacity { get => Frame.BackgroundOpacity; set => Frame.BackgroundOpacity = value; }
    [JsonIgnore] public bool Glow { get => Frame.Glow; set => Frame.Glow = value; }
    [JsonIgnore] public string GlowColor { get => Frame.GlowColor; set => Frame.GlowColor = value; }
    [JsonIgnore] public double GlowOpacity { get => Frame.GlowOpacity; set => Frame.GlowOpacity = value; }
    [JsonIgnore] public double GlowThickness { get => Frame.GlowThickness; set => Frame.GlowThickness = value; }
    [JsonIgnore] public int CornerRadius { get => Frame.CornerRadius; set => Frame.CornerRadius = value; }
    [JsonIgnore] public double BoxMargin { get => Layout.BoxMargin; set => Layout.BoxMargin = value; }
    [JsonIgnore] public double BoxPadding { get => Layout.BoxPadding; set => Layout.BoxPadding = value; }
    [JsonIgnore] public double CellSpacing { get => Layout.CellSpacing; set => Layout.CellSpacing = value; }
    [JsonIgnore] public bool CellShowBorder { get => Cell.ShowBorder; set => Cell.ShowBorder = value; }
    [JsonIgnore] public string CellBorderColor { get => Cell.BorderColor; set => Cell.BorderColor = value; }
    [JsonIgnore] public double CellBorderOpacity { get => Cell.BorderOpacity; set => Cell.BorderOpacity = value; }
    [JsonIgnore] public string CellBackground { get => Cell.Background; set => Cell.Background = value; }
    [JsonIgnore] public double CellBackgroundOpacity { get => Cell.BackgroundOpacity; set => Cell.BackgroundOpacity = value; }
    [JsonIgnore] public bool CellShowLabel { get => Cell.ShowLabel; set => Cell.ShowLabel = value; }
    [JsonIgnore] public double CellLabelHeightRatio { get => Cell.LabelHeightRatio; set => Cell.LabelHeightRatio = value; }
    [JsonIgnore] public double CellLabelFontRatio { get => Cell.LabelFontRatio; set => Cell.LabelFontRatio = value; }
    [JsonIgnore] public bool CellHoverTooltip { get => Cell.HoverTooltip; set => Cell.HoverTooltip = value; }
    [JsonIgnore] public double CellSpanX { get => Cell.SpanX; set => Cell.SpanX = value; }
    [JsonIgnore] public double CellSpanY { get => Cell.SpanY; set => Cell.SpanY = value; }
    [JsonIgnore] public bool ShowHeader { get => Header.Show; set => Header.Show = value; }
    [JsonIgnore] public double HeaderHeight { get => Header.Height; set => Header.Height = value; }
    [JsonIgnore] public double HeaderFontSize { get => Header.FontSize; set => Header.FontSize = value; }
    [JsonIgnore] public bool HoverAnimation { get => Hover.Animation; set => Hover.Animation = value; }
    [JsonIgnore] public double HoverScale { get => Hover.Scale; set => Hover.Scale = value; }
    [JsonIgnore] public string HoverBorderColor { get => Hover.BorderColor; set => Hover.BorderColor = value; }
    [JsonIgnore] public double HoverBorderOpacity { get => Hover.BorderOpacity; set => Hover.BorderOpacity = value; }
    [JsonIgnore] public string HoverBackground { get => Hover.Background; set => Hover.Background = value; }
    [JsonIgnore] public double HoverBackgroundOpacity { get => Hover.BackgroundOpacity; set => Hover.BackgroundOpacity = value; }
}

public sealed class BehaviorConfig
{
    public bool CloseOnBlankClick { get; set; } = true;
    public bool CloseOnEscape { get; set; } = true;
    public bool ToggleOnHotkey { get; set; } = true;
    public bool CloseOnFocusLost { get; set; } = true;
    public bool CloseAfterLaunch { get; set; } = true;
    public bool FocusTargetAfterLaunch { get; set; } = true;
    public int FocusWaitMs { get; set; } = 1500;

    /// <summary>被全屏应用顶掉时是否反复补顶。开启会与任务栏来回抢 Z 序 → 闪烁，默认关闭。</summary>
    public bool ResistFullscreenApps { get; set; } = false;

    /// <summary>
    /// 每次唤出时把 Z 序提到最前「一次」。只改 Z 序、不动位置尺寸与焦点，
    /// 因此不会造成反复争抢（闪烁来自反复推，而非这一次）。
    /// </summary>
    public bool TopmostOnShow { get; set; } = true;

    /// <summary>
    /// 铺满方式：topmost = 置顶覆盖（可能与任务栏争 Z 序）；
    /// exclusive = F11 式独占全屏（普通窗口铺满整屏并取前台，由 Shell 让开任务栏，不争抢）。
    /// </summary>
    public string FullscreenMode { get; set; } = "exclusive";

    /// <summary>托盘左键行为：toggle / show / none。</summary>
    public string TrayClickAction { get; set; } = "toggle";

    /// <summary>托盘左键是否跟随 ToggleOnHotkey（仅当 TrayClickAction=toggle 时有效）。</summary>
    public bool TrayToggleFollowsHotkeySetting { get; set; } = true;
}

public sealed class ConfigSection
{
    public bool HotReload { get; set; } = true;
    public int HotReloadDebounceMs { get; set; } = 300;
}

/// <summary>
/// 三合一配置根：程序（Window）+ 组件（Widget）/ 应用库（Apps）/ 画布布局（Canvas），全部落在单个 toolpie.json。
/// 顶层四节与设置窗口「程序设置 / 组件设置」两大组一一对应：
/// Window = 程序设置；Widget｜Apps｜Canvas = 组件设置。
/// </summary>
public sealed class ToolPieConfig
{
    /// <summary>程序设置：热键、画布网格、面板外观、交互行为、主题。</summary>
    public WindowConfig Window { get; set; } = new();

    /// <summary>组件设置 · 分组样式：Frame / Layout / Cell / Header / Hover。</summary>
    public WidgetStyleConfig Widget { get; set; } = new();

    /// <summary>组件设置 · 应用库。</summary>
    public AppsConfig Apps { get; set; } = new();

    /// <summary>组件设置 · 画布布局。</summary>
    public CanvasFile Canvas { get; set; } = new();
}

public sealed class WindowConfig
{
    public HotkeyConfig Hotkey { get; set; } = new();
    public CanvasConfig Canvas { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();
    public BehaviorConfig Behavior { get; set; } = new();
    public ConfigSection Config { get; set; } = new();

    /// <summary>overlay 呈现方式：fullscreen = 全屏覆盖；borderless = 无边框浮窗；windowed = 带标题栏常规窗口。</summary>
    public string WindowMode { get; set; } = "fullscreen";

    /// <summary>界面主题：dark / light / system（跟随系统）。</summary>
    public string Theme { get; set; } = "dark";
}

public sealed class AppEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>可执行文件，或 .lnk 快捷方式路径。</summary>
    public string Path { get; set; } = "";

    public string Args { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool RunAs { get; set; }

    /// <summary>留空则自动提取图标。</summary>
    public string Icon { get; set; } = "";
}

public sealed class AppsConfig
{
    public List<AppEntry> Apps { get; set; } = new();
}

public sealed class WidgetInstance
{
    public string Id { get; set; } = "";

    /// <summary>分组标题（显示在 header 上；留空则回退显示 Id）。</summary>
    public string Title { get; set; } = "";

    /// <summary>
    /// 组内图标尺寸（每个图标占几格）：0=跟随全局 widget.cellSpanX/Y，1=小，2=中，3=大。
    /// 值越大单个图标越大、同框能放下的图标越少。
    /// </summary>
    public int IconSpan { get; set; }

    public int Col { get; set; }
    public int Row { get; set; }
    public int ColSpan { get; set; } = 1;
    public int RowSpan { get; set; } = 1;
    public List<string> Apps { get; set; } = new();
}

public sealed class CanvasFile
{
    public List<WidgetInstance> Widgets { get; set; } = new();
}
