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
    public string AcrylicTint { get; set; } = "#1E1E1E";
    public double AcrylicOpacity { get; set; } = 0.85;
    public int CornerRadius { get; set; } = 8;
    public bool ShowGridLines { get; set; }
    public int AnimationMs { get; set; } = 150;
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
    public bool KeepBackup { get; set; } = true;
}

public sealed class WindowConfig
{
    public HotkeyConfig Hotkey { get; set; } = new();
    public CanvasConfig Canvas { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();
    public BehaviorConfig Behavior { get; set; } = new();
    public ConfigSection Config { get; set; } = new();
    public bool StartWithWindows { get; set; } = true;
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
    public string Type { get; set; } = "launcher";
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
