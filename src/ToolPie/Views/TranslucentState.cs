namespace ToolPie.Views;

/// <summary>overlay 是否正在使用「透明直透」backdrop（TranslucentTintBackdrop）。
/// 画布据此决定要不要画不透明底色：直透模式下画布若画纯色矩形，等于把窗外内容钉死。
/// 由 TranslucentTintBackdrop 在连接成功/断开时维护；一旦后路（DWM/WUC 不可用）失败保持 false，
/// 画布自动回落回不透明实心面板。Acrylic 模式与设置窗口预览不使用此状态。</summary>
public static class TranslucentState
{
    public static bool Active;
}