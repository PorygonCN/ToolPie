using System;
using System.Collections.Generic;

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
    public int AnimationMs { get; set; } = 200;
}

/// <summary>程序框与内部程序的外观：边框、底色、悬停反馈。</summary>
public sealed class WidgetStyleConfig
{
    // ---- 程序框（整个框）----
    public bool ShowBorder { get; set; } = true;
    public string BorderColor { get; set; } = "#7FA3D9";
    public double BorderOpacity { get; set; } = 0.20;
    public double BorderThickness { get; set; } = 1;
    public string Background { get; set; } = "#12203A";
    public double BackgroundOpacity { get; set; } = 0.30;

    /// <summary>柔光外圈：在实线边框外再套一层很淡的粗边，把锐利的硬线化成软边。</summary>
    public bool Glow { get; set; } = true;
    public string GlowColor { get; set; } = "#5C7FB2";
    public double GlowOpacity { get; set; } = 0.06;
    public double GlowThickness { get; set; } = 3;

    // ---- 内部程序（框里每一个应用格）----
    public bool CellShowBorder { get; set; } = false;
    public string CellBorderColor { get; set; } = "#9DBBEA";
    public double CellBorderOpacity { get; set; } = 0.15;
    public string CellBackground { get; set; } = "#162746";
    public double CellBackgroundOpacity { get; set; } = 0.42;

    // ---- 内部程序：名称 ----
    /// <summary>是否在图标下方显示应用名称；关闭则图标占满整格。</summary>
    public bool CellShowLabel { get; set; } = true;

    /// <summary>名称区高度 = 组件高度 × 该比例（随组件高度等比缩放）。</summary>
    public double CellLabelHeightRatio { get; set; } = 0.24;

    /// <summary>名称字号 = 名称区高度 × 该比例（行高恒等于名称区高度，保证单行不溢出）。</summary>
    public double CellLabelFontRatio { get; set; } = 0.62;

    /// <summary>悬停时用提示浮层补全被省略的名称。</summary>
    public bool CellHoverTooltip { get; set; } = true;

    // ---- 内部单个组件的大小（以「格子数」为单位）----
    /// <summary>单个应用格横向占几格：1=与格子等大，2=横向占两格（组件随之变大）。</summary>
    public double CellSpanX { get; set; } = 1;

    /// <summary>单个应用格纵向占几格。</summary>
    public double CellSpanY { get; set; } = 1;

    // ---- 布局边距 ----
    /// <summary>程序框外边距：相邻框之间留出的空隙（每侧取一半）。</summary>
    public double BoxMargin { get; set; } = 6;

    /// <summary>程序框内边距：边框到内部应用格的距离。</summary>
    public double BoxPadding { get; set; } = 6;

    /// <summary>内部应用格之间的间隔。</summary>
    public double CellSpacing { get; set; } = 6;

    // ---- 程序组 header（标题栏）----
    /// <summary>是否显示程序组 header（标题 + 设置按钮）。</summary>
    public bool ShowHeader { get; set; } = true;
    /// <summary>header 高度（像素）。</summary>
    public double HeaderHeight { get; set; } = 26;
    /// <summary>header 标题字号。</summary>
    public double HeaderFontSize { get; set; } = 12;

    // ---- 悬停（hover）----
    public bool HoverAnimation { get; set; } = true;
    public double HoverScale { get; set; } = 1.04;
    public string HoverBorderColor { get; set; } = "#7FA3D9";
    public double HoverBorderOpacity { get; set; } = 0.30;
    public string HoverBackground { get; set; } = "#1A2C4A";
    public double HoverBackgroundOpacity { get; set; } = 0.32;

    /// <summary>内部程序格圆角。</summary>
    public int CornerRadius { get; set; } = 20;

    /// <summary>计算某程序组的实际图标占格数（IconSpan>0 时覆盖全局值）。</summary>
    public (int x, int y) IconSpanFor(WidgetInstance widget)
    {
        var span = Math.Max(0, widget.IconSpan);
        if (span > 0) return (span, span);
        return (Math.Max(1, (int)Math.Round(CellSpanX)), Math.Max(1, (int)Math.Round(CellSpanY)));
    }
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

/// <summary>三合一配置根：窗口/样式/行为 + 应用库 + 画布布局，全部落在单个 toolpie.json。</summary>
public sealed class ToolPieConfig
{
    public WindowConfig Window { get; set; } = new();
    public AppsConfig Apps { get; set; } = new();
    public CanvasFile Canvas { get; set; } = new();
}

public sealed class WindowConfig
{
    public HotkeyConfig Hotkey { get; set; } = new();
    public CanvasConfig Canvas { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();
    public WidgetStyleConfig Widget { get; set; } = new();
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

    /// <summary>程序组标题（显示在 header 上；留空则回退显示 Id）。</summary>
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
