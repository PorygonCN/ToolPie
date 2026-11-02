using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using ToolPie.Config;
using ToolPie.Services;
using Windows.Foundation;

namespace ToolPie.Views;

/// <summary>程序框组件：内部按占格数排布图标（colSpan × rowSpan 个格子）。</summary>
public sealed class LauncherWidget : UserControl
{
    private readonly WidgetStyleConfig _s;
    private readonly int _animMs;
    private readonly int _spanX = 1;
    private readonly int _spanY = 1;

    public LauncherWidget(
        WidgetInstance widget,
        IReadOnlyList<AppEntry> apps,
        double cellSize,
        WindowConfig cfg,
        Action closeOverlay)
    {
        _s = cfg.Widget;
        _animMs = Math.Clamp(cfg.Overlay.AnimationMs, 0, 1000);

        // 单个组件的大小以「格子数」表达：占 N 格 → 框内行列数相应变少，每个组件随之变大
        _spanX = Math.Max(1, (int)Math.Round(_s.CellSpanX));
        _spanY = Math.Max(1, (int)Math.Round(_s.CellSpanY));
        var cols = Math.Max(1, widget.ColSpan / _spanX);
        var rows = Math.Max(1, widget.RowSpan / _spanY);

        Background = UiColor.Brush("#000000", 0);

        var grid = new Grid
        {
            // 子格之间的间隔
            ColumnSpacing = Math.Max(0, _s.CellSpacing),
            RowSpacing = Math.Max(0, _s.CellSpacing),
        };
        // 用星号均分：外框的边框厚度就不会把格子挤到框外
        for (var c = 0; c < cols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var placed = 0;
        foreach (var app in apps.Take(cols * rows))
        {
            var cell = CreateCell(app, cellSize, cfg.Behavior, closeOverlay);
            Grid.SetColumn(cell, placed % cols);
            Grid.SetRow(cell, placed / cols);
            grid.Children.Add(cell);
            placed++;
        }

        var frame = new Border
        {
            Child = grid,
            CornerRadius = new CornerRadius(_s.CornerRadius),
            BorderBrush = UiColor.Brush(_s.BorderColor, _s.BorderOpacity),
            BorderThickness = new Thickness(_s.ShowBorder ? _s.BorderThickness : 0),
            Background = UiColor.Brush(_s.Background, _s.BackgroundOpacity),
            // 内边距：边框到内部应用格的距离
            Padding = new Thickness(Math.Max(0, _s.BoxPadding)),
        };

        // 程序框整体悬停：幅度取一半，避免和内部格的放大叠加过头
        frame.PointerEntered += (_, _) =>
        {
            AnimateScale(frame, 1 + (_s.HoverScale - 1) * 0.5);
            frame.BorderBrush = UiColor.Brush(_s.HoverBorderColor, _s.HoverBorderOpacity * 0.6);
            frame.Background = UiColor.Brush(_s.HoverBackground, _s.HoverBackgroundOpacity * 0.5);
        };
        frame.PointerExited += (_, _) =>
        {
            AnimateScale(frame, 1);
            frame.BorderBrush = UiColor.Brush(_s.BorderColor, _s.BorderOpacity);
            frame.Background = UiColor.Brush(_s.Background, _s.BackgroundOpacity);
        };

        Content = BuildOuter(frame);
    }

    /// <summary>柔光外圈：在实线边框外再套一层很淡的粗边，把锐利硬线化成软边。</summary>
    private FrameworkElement BuildOuter(Border frame)
    {
        if (!_s.Glow || _s.GlowThickness <= 0) return frame;

        return new Border
        {
            Child = frame,
            BorderBrush = UiColor.Brush(_s.GlowColor, _s.GlowOpacity),
            BorderThickness = new Thickness(_s.GlowThickness),
            CornerRadius = new CornerRadius(_s.CornerRadius + _s.GlowThickness),
            Background = UiColor.Brush("#000000", 0),
        };
    }

    private FrameworkElement CreateCell(AppEntry app, double cellSize, BehaviorConfig behavior, Action closeOverlay)
    {
        var showLabel = _s.CellShowLabel;
        var ratio = Math.Clamp(_s.CellLabelHeightRatio, 0.05, 0.45);
        var fontRatio = Math.Clamp(_s.CellLabelFontRatio, 0.20, 0.90);

        // 组件实际尺寸 ≈ 单格 × 占格数（真实尺寸以 SizeChanged 为准，这里只给初值）
        var approxH = cellSize * _spanY;
        var labelHeight = showLabel ? approxH * ratio : 0;

        var image = new Image
        {
            Width = Math.Max(8, approxH - labelHeight),
            Height = Math.Max(8, approxH - labelHeight),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Source = IconService.GetBitmap(app.Path) ?? null,
        };

        var content = new Grid();
        TextBlock? name = null;
        RowDefinition? labelRow = null;

        if (showLabel)
        {
            // 上：图标区（占满剩余高度）；下：名称区（高度在 SizeChanged 里按组件真实高度算）
            labelRow = new RowDefinition { Height = new GridLength(labelHeight) };
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(labelRow);

            name = new TextBlock
            {
                Text = app.Name,
                FontSize = Math.Clamp(labelHeight * fontRatio, 8, 400),
                LineHeight = labelHeight,               // 行高跟名称区高度一致，单行不会溢出
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Opacity = 0.85,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UiColor.Brush("#FFFFFF", 0.9),
            };

            Grid.SetRow(image, 0);
            Grid.SetRow(name, 1);
            content.Children.Add(image);
            content.Children.Add(name);
        }
        else
        {
            // 不显示名称：图标独占整格
            content.Children.Add(image);
        }

        // 一切按「组件真实高度」等比推导：名称区高度、字号、行高、图标边长
        content.SizeChanged += (_, e) =>
        {
            var h = e.NewSize.Height;
            var lh = showLabel ? h * ratio : 0;

            if (labelRow != null) labelRow.Height = new GridLength(lh);
            if (name != null)
            {
                name.FontSize = Math.Clamp(lh * fontRatio, 8, 400);
                name.LineHeight = lh;
            }

            var availH = Math.Max(0, h - lh);
            var side = Math.Min(e.NewSize.Width, availH);   // 占满可用区域（去掉内边距后），不再额外缩水
            if (side < 4) return;
            image.Width = side;
            image.Height = side;
        };

        var flat = UiColor.Brush(_s.CellBackground, _s.CellBackgroundOpacity);
        var flatBorder = UiColor.Brush(_s.CellBorderColor, _s.CellBorderOpacity);
        var hover = UiColor.Brush(_s.HoverBackground, _s.HoverBackgroundOpacity);
        var hoverBorder = UiColor.Brush(_s.HoverBorderColor, _s.HoverBorderOpacity);

        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(2),
            Background = flat,
            BorderBrush = flatBorder,
            BorderThickness = new Thickness(_s.CellShowBorder ? _s.BorderThickness : 0),
            CornerRadius = new CornerRadius(_s.CornerRadius),
        };

        // 名称被省略（或干脆不显示）时，悬停用浮层补全
        if (_s.CellHoverTooltip)
            ToolTipService.SetToolTip(button, app.Name);

        // 同时改主题资源键：让系统自带的 hover 过渡也用我们的颜色，
        // 否则控件模板的视觉状态动画会盖掉直接赋值。
        button.Resources["ButtonBackground"] = flat;
        button.Resources["ButtonBackgroundPointerOver"] = hover;
        button.Resources["ButtonBorderBrush"] = flatBorder;
        button.Resources["ButtonBorderBrushPointerOver"] = hoverBorder;

        button.PointerEntered += (_, _) =>
        {
            AnimateScale(button, _s.HoverScale);
            button.Background = hover;
            button.BorderBrush = hoverBorder;
        };
        button.PointerExited += (_, _) =>
        {
            AnimateScale(button, 1);
            button.Background = flat;
            button.BorderBrush = flatBorder;
        };

        button.Click += (_, _) =>
        {
            AppLauncher.Launch(app, behavior, behavior.CloseAfterLaunch ? closeOverlay : null);
        };

        return button;
    }

    /// <summary>缩放过渡；关闭动画时直接跳到目标值。</summary>
    private void AnimateScale(FrameworkElement el, double to)
    {
        if (!_s.HoverAnimation || _animMs <= 0)
        {
            var now = el.RenderTransform as ScaleTransform;
            if (now != null) { now.ScaleX = to; now.ScaleY = to; }
            return;
        }

        var st = el.RenderTransform as ScaleTransform;
        if (st == null)
        {
            st = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
            el.RenderTransformOrigin = new Point(0.5, 0.5);
            el.RenderTransform = st;
        }

        var sb = new Storyboard();
        var dur = new Duration(TimeSpan.FromMilliseconds(_animMs));

        // 缓出曲线：直给的线性缩放会显得"硬"，末尾减速才柔和
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var ax = new DoubleAnimation { To = to, Duration = dur, EasingFunction = ease };
        Storyboard.SetTarget(ax, st);
        Storyboard.SetTargetProperty(ax, "ScaleX");

        var ay = new DoubleAnimation { To = to, Duration = dur, EasingFunction = ease };
        Storyboard.SetTarget(ay, st);
        Storyboard.SetTargetProperty(ay, "ScaleY");

        sb.Children.Add(ax);
        sb.Children.Add(ay);
        sb.Begin();
    }
}
