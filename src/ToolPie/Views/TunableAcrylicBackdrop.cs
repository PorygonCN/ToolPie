using System;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace ToolPie.Views;

/// <summary>
/// 基于 DesktopAcrylicController 的可调背景（WinAppSDK 1.8 composition 管道，
/// 经过实测这是本窗口栈唯一可靠的「实时透出」路径——SystemBackdrop=null 时 WinUI3 窗口底是纯黑）。
///
/// 视觉模型：直透 → 毛玻璃 = 直透 + 磨砂。
/// 本类只在毛玻璃开启时使用（acrylic=true，TintOpacity/LuminosityOpacity 取配置滑块值）。
/// 关闭毛玻璃时 OverlayWindow 直接 SystemBackdrop = null（连采样模糊一起去掉）+ 画布不透明底色垫底；
/// 不保留「零参量 acrylic」的原因：DWM 对桌面内容采样本身就带模糊，删掉参量模糊依然在，开关成了摆设。
/// </summary>
public sealed class TunableAcrylicBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _config;
    private readonly bool _acrylic;
    private readonly Color _tint;
    private readonly float _tintOpacity;
    private readonly float _luminosityOpacity;
    private readonly Color _fallback;
    private readonly SystemBackdropTheme _theme;

    public TunableAcrylicBackdrop(
        bool acrylic,
        Color tint,
        float tintOpacity,
        float luminosityOpacity,
        Color fallback,
        string theme)
    {
        _acrylic = acrylic;
        _tint = tint;
        _tintOpacity = tintOpacity;
        _luminosityOpacity = luminosityOpacity;
        _fallback = fallback;
        _theme = theme switch
        {
            "light" => SystemBackdropTheme.Light,
            "dark" => SystemBackdropTheme.Dark,
            _ => SystemBackdropTheme.Default,
        };
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        _controller = new DesktopAcrylicController
        {
            TintColor = _acrylic ? _tint : Microsoft.UI.Colors.Transparent,
            TintOpacity = _acrylic ? _tintOpacity : 0f,
            LuminosityOpacity = _acrylic ? _luminosityOpacity : 0f,
            FallbackColor = _acrylic ? _fallback : Microsoft.UI.Colors.Transparent,
        };
        _config = new SystemBackdropConfiguration
        {
            Theme = _theme,
            IsInputActive = true,
        };
        _controller.AddSystemBackdropTarget(connectedTarget);
        _controller.SetSystemBackdropConfiguration(_config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);

        _controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        _controller?.Dispose();
        _controller = null;

        // SystemBackdropConfiguration 不可释放，置空交给 GC
        _config = null;
    }
}