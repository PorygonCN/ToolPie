using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ToolPie.Config;

public sealed class HotkeyConfig
{
    public string Primary { get; set; } = "Alt+Space";
    public string? Backup { get; set; }
}

public sealed class CanvasConfig
{
    /// <summary>
    /// 网格列数（记录值，不在设置面板展示）：以「格子边长」(CellSize) 为锚点，由程序按画布
    /// 尺寸反推（GridMetrics.ComputeFromCellSize，默认 64px 时 FHD≈30 列 / 4K≈60 列），算完回写到此字段
    /// 方便从配置文件看到当前生效的网格。手工改它只会被下次渲染复核覆盖——真正决定网格的是 CellSize。
    /// </summary>
    public int Columns { get; set; } = 12;

    /// <summary>
    /// 格子边长锚点（设置面板「格子边长」可调、也可直接改配置文件）：每个网格格的边长（像素）。
    /// 列数/行数都由它反推（格子越大列数越少），整个 overlay（组件尺寸、组内图标）都以格为单位，
    /// 任何屏幕分辨率下格子视觉大小一致。
    /// </summary>
    public int CellSize { get; set; } = 64;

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

    /// <summary>毛玻璃之上的面板底色（十六进制 #RRGGBB）。</summary>
    public string Background { get; set; } = "#0C1320";

    /// <summary>底色不透明度：0=完全透明（只剩毛玻璃），1=纯色不透明。</summary>
    public double BackgroundOpacity { get; set; } = 0.20;

    /// <summary>背景图路径（绝对值；留空 = 无背景图，纯用底色）。</summary>
    public string BackgroundImage { get; set; } = "";

    /// <summary>背景图不透明度：0=完全透明，1=不透明（盖住底色）。</summary>
    public double BackgroundImageOpacity { get; set; } = 0.35;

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
    public bool ShowLabel { get; set; } = false;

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
    public string BorderColor { get; set; } = "#5B9CFF";  // 精炼强调蓝：悬停只亮一圈描边，不炸色
    public double BorderOpacity { get; set; } = 0.70;
    public string Background { get; set; } = "#FFFFFF";   // 悬停瓷片更亮一层：聚光灯效果
    public double BackgroundOpacity { get; set; } = 0.12;
}

/// <summary>
/// 实例级样式覆盖（可选，canvas.widgets[].style）：只存「显式改过」的项，null = 跟随全局默认（Widget 节）。
/// 全局默认修改时：未覆盖项自动跟随新默认；已覆盖项保持实例值（合并规则见 <see cref="WidgetStyleConfig.ForWidget"/>）。
/// 字段命名 = 段落前缀（Frame/Layout/Cell/Header/Hover）+ 字段名，与全局默认一一对应；
/// Cell.SpanX/SpanY 不在此列（实例的图标占格走 IconSpan，0=跟随全局）。
/// </summary>
public sealed class WidgetStyleOverride
{
    // 全部字段可为 null：null = 跟随全局默认（不参与序列化，配置里只出现显式改过的项）。
    // 保存时逐项填值；设置页按字段做「跟随默认 / 自定义」切换。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? FrameShowBorder { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FrameBorderColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameBorderOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameBorderThickness { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FrameBackground { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameBackgroundOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? FrameGlow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FrameGlowColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameGlowOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? FrameGlowThickness { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? FrameShadow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? FrameCornerRadius { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LayoutBoxMargin { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LayoutBoxPadding { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? LayoutCellSpacing { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CellShowBorder { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CellBorderColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CellBorderOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CellBackground { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CellBackgroundOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CellShowLabel { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CellLabelHeightRatio { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? CellLabelFontRatio { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? CellHoverTooltip { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? HeaderShow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HeaderHeight { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HeaderFontSize { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? HoverAnimation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? HoverBorderColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HoverBorderOpacity { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? HoverBackground { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? HoverBackgroundOpacity { get; set; }

    /// <summary>已显式覆盖（非 null）的字段数，供设置页显示「外观自立 N 项」。排除自身计算属性。</summary>
    [JsonIgnore]
    public int OverriddenCount => GetType().GetProperties()
        .Where(p => p.Name != nameof(OverriddenCount))
        .Count(p => p.GetValue(this) != null);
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

    /// <summary>
    /// 计算某组件的生效样式：实例无覆盖（Style 为 null）→ 直接返回全局默认（不新建对象）；
    /// 有覆盖 → 逐字段合并为「覆盖值 ?? 全局默认」。因此全局默认改动后，
    /// 未覆盖的项自动跟随新默认，已覆盖的项保持实例值（即「默认值则跟随、不同则不理会」）。
    /// </summary>
    public WidgetStyleConfig ForWidget(WidgetInstance widget)
    {
        var ov = widget.Style;
        if (ov == null) return this;

        return new WidgetStyleConfig
        {
            Frame = new WidgetFrameStyle
            {
                ShowBorder = ov.FrameShowBorder ?? Frame.ShowBorder,
                BorderColor = ov.FrameBorderColor ?? Frame.BorderColor,
                BorderOpacity = ov.FrameBorderOpacity ?? Frame.BorderOpacity,
                BorderThickness = ov.FrameBorderThickness ?? Frame.BorderThickness,
                Background = ov.FrameBackground ?? Frame.Background,
                BackgroundOpacity = ov.FrameBackgroundOpacity ?? Frame.BackgroundOpacity,
                Glow = ov.FrameGlow ?? Frame.Glow,
                GlowColor = ov.FrameGlowColor ?? Frame.GlowColor,
                GlowOpacity = ov.FrameGlowOpacity ?? Frame.GlowOpacity,
                GlowThickness = ov.FrameGlowThickness ?? Frame.GlowThickness,
                Shadow = ov.FrameShadow ?? Frame.Shadow,
                CornerRadius = ov.FrameCornerRadius ?? Frame.CornerRadius,
            },
            Layout = new WidgetLayoutStyle
            {
                BoxMargin = ov.LayoutBoxMargin ?? Layout.BoxMargin,
                BoxPadding = ov.LayoutBoxPadding ?? Layout.BoxPadding,
                CellSpacing = ov.LayoutCellSpacing ?? Layout.CellSpacing,
            },
            Cell = new WidgetCellStyle
            {
                ShowBorder = ov.CellShowBorder ?? Cell.ShowBorder,
                BorderColor = ov.CellBorderColor ?? Cell.BorderColor,
                BorderOpacity = ov.CellBorderOpacity ?? Cell.BorderOpacity,
                Background = ov.CellBackground ?? Cell.Background,
                BackgroundOpacity = ov.CellBackgroundOpacity ?? Cell.BackgroundOpacity,
                ShowLabel = ov.CellShowLabel ?? Cell.ShowLabel,
                LabelHeightRatio = ov.CellLabelHeightRatio ?? Cell.LabelHeightRatio,
                LabelFontRatio = ov.CellLabelFontRatio ?? Cell.LabelFontRatio,
                HoverTooltip = ov.CellHoverTooltip ?? Cell.HoverTooltip,
            },
            Header = new WidgetHeaderStyle
            {
                Show = ov.HeaderShow ?? Header.Show,
                Height = ov.HeaderHeight ?? Header.Height,
                FontSize = ov.HeaderFontSize ?? Header.FontSize,
            },
            Hover = new WidgetHoverStyle
            {
                Animation = ov.HoverAnimation ?? Hover.Animation,
                BorderColor = ov.HoverBorderColor ?? Hover.BorderColor,
                BorderOpacity = ov.HoverBorderOpacity ?? Hover.BorderOpacity,
                Background = ov.HoverBackground ?? Hover.Background,
                BackgroundOpacity = ov.HoverBackgroundOpacity ?? Hover.BackgroundOpacity,
            },
        };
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

    /// <summary>
    /// 开机自启（默认关闭）。写 HKCU\...\CurrentVersion\Run 的「ToolPie」值，
    /// 由启动 / 设置保存 / 配置热加载时同步到注册表；设置页与托盘右键菜单改的是同一状态。
    /// </summary>
    public bool AutoStart { get; set; } = false;
}

public sealed class ConfigSection
{
    public bool HotReload { get; set; } = true;
    public int HotReloadDebounceMs { get; set; } = 300;
}

/// <summary>自动检查更新设置（程序设置 → 更新）。</summary>
public sealed class UpdateConfig
{
    /// <summary>启动时是否静默检查 GitHub 上是否有新版本（默认开；无更新不打扰）。</summary>
    public bool CheckOnStartup { get; set; } = true;

    /// <summary>发现新版本后的处理方式：notify = 弹通知仅提醒（点击跳转 GitHub 发布页）；auto = 后台下载并自动更新。</summary>
    public string Mode { get; set; } = "notify";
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
    public UpdateConfig Update { get; set; } = new();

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

/// <summary>待办条目（待办面板组件里的每一项）。</summary>
public sealed class TodoEntry
{
    /// <summary>待办文本。</summary>
    public string Text { get; set; } = "";

    /// <summary>是否已完成（勾选后隐藏，数据仍落盘保留记录）。</summary>
    public bool Done { get; set; }
}

/// <summary>文件窗条目：一个文件或文件夹（Type=file 的组件里的一项）。</summary>
public sealed class FileEntry
{
    /// <summary>显示名称（留空自动取路径的文件名 / 文件夹名）。</summary>
    public string Name { get; set; } = "";

    /// <summary>文件 / 文件夹绝对路径。点按：文件用系统默认程序打开，文件夹直接用资源管理器打开该目录。</summary>
    public string Path { get; set; } = "";
}

public sealed class WidgetInstance
{
    public string Id { get; set; } = "";

    /// <summary>
    /// 组件类型：apps = 应用分组（默认，渲染应用格）；todo = 待办面板（渲染待办列表）；
    /// file = 文件窗（渲染文件 / 文件夹瓷片）。
    /// 旧配置没有该字段，反序列化回退默认 "apps"，行为不变。
    /// </summary>
    public string Type { get; set; } = "apps";

    /// <summary>待办条目（Type=todo 时有效；已完成的条目勾选后不再显示）。</summary>
    public List<TodoEntry> Todos { get; set; } = new();

    /// <summary>文件窗条目（Type=file 时有效）：文件 / 文件夹路径，点按直接打开。</summary>
    public List<FileEntry> Files { get; set; } = new();

    /// <summary>分组标题（显示在 header 上；留空则回退显示 Id）。</summary>
    public string Title { get; set; } = "";

    /// <summary>
    /// 组内图标尺寸（每个图标占几格）：0=跟随全局 widget.cellSpanX/Y，1=小，2=中，3=大。
    /// 值越大单个图标越大、同框能放下的图标越少。
    /// </summary>
    public int IconSpan { get; set; }

    /// <summary>实例级样式覆盖（可选）：null = 完全跟随全局组件默认（Widget 节）；
    /// 有值则逐字段合并（覆盖 ?? 全局默认），未覆盖项仍跟随全局默认并随其改动同步。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WidgetStyleOverride? Style { get; set; }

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
