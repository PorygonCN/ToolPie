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
/// 视觉模型两层化：直透 → 毛玻璃 = 直透 + 磨砂。
/// - acrylic=false：Tint/Luminosity 全部归零 = 近乎清晰的半透明直透（无磨砂），
///   仅剩 DWM 采样带来的极轻微软化，肉眼接近「直接看穿」；面板明暗由「面板底色/浓度」控制。
/// - acrylic=true：在直透之上叠加可调色调（TintColor/TintOpacity）与亮度层
///   （LuminosityOpacity），即真正的磨砂质感——AcrylicTint/AcrylicOpacity/AcrylicLuminosity 全部真实生效
///   （DesktopAcrylicBackdrop 是死写的，没有这些调参口，本类取代它）。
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