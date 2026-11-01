using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using ToolPie.Config;
using ToolPie.Services;

namespace ToolPie.Views;

/// <summary>程序框组件：内部按占格数排布图标（colSpan × rowSpan 个格子）。</summary>
public sealed class LauncherWidget : UserControl
{
    public LauncherWidget(
        WidgetInstance widget,
        IReadOnlyList<AppEntry> apps,
        double cellSize,
        BehaviorConfig behavior,
        Action closeOverlay)
    {
        var cols = Math.Max(1, widget.ColSpan);
        var rows = Math.Max(1, widget.RowSpan);

        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));

        var grid = new Grid();
        for (var c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cellSize) });
        for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(cellSize) });

        var placed = 0;
        foreach (var app in apps.Take(cols * rows))
        {
            var col = placed % cols;
            var row = placed / cols;
            var cell = CreateCell(app, cellSize, behavior, closeOverlay);
            Grid.SetColumn(cell, col);
            Grid.SetRow(cell, row);
            grid.Children.Add(cell);
            placed++;
        }

        Content = grid;
    }

    private static FrameworkElement CreateCell(AppEntry app, double cellSize, BehaviorConfig behavior, Action closeOverlay)
    {
        var iconSize = cellSize * 0.5;
        var fontSize = Math.Clamp(cellSize * 0.12, 10, 15);

        var image = new Image
        {
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            Source = IconService.GetBitmap(app.Path) ?? null,
        };

        var name = new TextBlock
        {
            Text = app.Name,
            FontSize = fontSize,
            Opacity = 0.85,
            MaxWidth = cellSize * 0.8,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(230, 255, 255, 255)),
        };

        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        stack.Children.Add(image);
        stack.Children.Add(name);

        var button = new Button
        {
            Content = stack,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(4),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(28, 255, 255, 255)),
            CornerRadius = new CornerRadius(8),
        };

        button.Click += (_, _) =>
        {
            AppLauncher.Launch(app, behavior, behavior.CloseAfterLaunch ? closeOverlay : null);
        };

        return button;
    }
}
