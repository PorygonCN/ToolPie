using System;
using Windows.Foundation;

namespace ToolPie.Views;

/// <summary>
/// 画布上可交互组件的公共契约：应用分组（LauncherWidget）与待办面板（TodoWidget）都实现它，
/// 宿主 CanvasHost 用同一套逻辑处理「拖动移动 / 缩放 / 右键菜单 / header 设置」，不必再按类型分支。
/// </summary>
public interface IWidgetView
{
    /// <summary>拖动移动中：参数为相对本组件左上角的坐标。</summary>
    event Action<IWidgetView, Point>? MoveDrag;

    /// <summary>拖动移动松手。</summary>
    event Action<IWidgetView>? MoveEnd;

    /// <summary>组件空白处右键：由宿主弹出组件菜单。</summary>
    event Action<IWidgetView, Point>? WidgetMenuRequested;

    /// <summary>点击 header 的设置按钮（待办面板不提供，可永不触发）。</summary>
    event Action<IWidgetView>? HeaderSettingsClicked;

    /// <summary>右下角拖拽调尺寸：参数为拖拽后的宽高（像素）。</summary>
    event Action<IWidgetView, double, double>? ResizeDrag;

    /// <summary>尺寸拖拽松手。</summary>
    event Action<IWidgetView>? ResizeEnd;
}