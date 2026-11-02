using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;

namespace ToolPie.Views;

/// <summary>
/// 布局可视化编辑器：等比例缩放预览，可拖动换位 / 右下角缩放，吸附格线，
/// 禁止重叠、禁止超出画布。所有改动先落在内存模型，保存时才写 json。
/// </summary>
public sealed class CanvasEditor : UserControl
{
    private sealed class Handle
    {
        public WidgetInstance Widget = null!;
        public Border Visual = null!;
        public TextBlock Label = null!;
    }

    private readonly WindowConfig _cfg;
    private readonly AppsConfig _apps;
    private readonly Canvas _stage = new();
    private readonly List<WidgetInstance> _widgets;
    private readonly List<Handle> _handles = new();
    private GridMetrics? _metrics;

    /// <summary>预览相对真实屏幕的缩放比例。</summary>
    public double PreviewScale { get; }

    public event Action? SomethingChanged;

    public CanvasEditor(WindowConfig cfg, AppsConfig apps, CanvasFile canvas, double previewScale)
    {
        _cfg = cfg;
        _apps = apps;
        PreviewScale = previewScale;
        _widgets = canvas.Widgets;

        // 预览直接用面板的真实配色，所见即所得；
        // 预览本身没有毛玻璃可透，过淡会看不清，所以给浓度兜一个下限。
        Content = new Border
        {
            Child = _stage,
            Background = UiColor.Brush(_cfg.Overlay.Background, Math.Max(_cfg.Overlay.BackgroundOpacity, 0.25)),
            BorderBrush = UiColor.Brush(_cfg.Overlay.GridLineColor, Math.Max(_cfg.Overlay.GridLineOpacity, 0.35)),
            BorderThickness = new Thickness(1),
        };

        SizeChanged += (_, _) => Render();
        Loaded += (_, _) => Render();
    }

    public void Render()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var m = GridMetrics.Compute(ActualWidth, ActualHeight,
            _cfg.Canvas.Columns,
            Math.Max(1, (int)Math.Round(_cfg.Canvas.CellMinSize * PreviewScale)),
            _cfg.Canvas.PaddingMode);

        _metrics = m;
        _stage.Children.Clear();
        _handles.Clear();

        DrawGridLines(m);

        foreach (var w in _widgets)
        {
            var handle = CreateHandle(w, m);
            _handles.Add(handle);
            _stage.Children.Add(handle.Visual);
        }
    }

    private void DrawGridLines(GridMetrics m)
    {
        for (var i = 0; i <= m.Columns; i++)
        {
            _stage.Children.Add(new Line
            {
                X1 = m.Left(i), Y1 = m.Top(0), X2 = m.Left(i), Y2 = m.Top(m.Rows),
                Stroke = UiColor.Brush(_cfg.Overlay.GridLineColor, Math.Max(_cfg.Overlay.GridLineOpacity, 0.18)),
            });
        }

        for (var j = 0; j <= m.Rows; j++)
        {
            _stage.Children.Add(new Line
            {
                X1 = m.Left(0), Y1 = m.Top(j), X2 = m.Left(m.Columns), Y2 = m.Top(j),
                Stroke = UiColor.Brush(_cfg.Overlay.GridLineColor, Math.Max(_cfg.Overlay.GridLineOpacity, 0.18)),
            });
        }
    }

    private Handle CreateHandle(WidgetInstance w, GridMetrics m)
    {
        var label = new TextBlock
        {
            Text = WidgetText(w),
            FontSize = 12,
            IsHitTestVisible = false,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, 4, 6, 0),
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(230, 255, 255, 255)),
        };

        var grip = new Border
        {
            Width = 14, Height = 14,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(180, 255, 255, 255)),
            CornerRadius = new CornerRadius(3),
        };

        // 框体用程序框的真实配色（下限保证编辑时可辨识），缩放手柄仍用高亮白保持可操作感
        var visual = new Border
        {
            Child = new Grid { Children = { label, grip } },
            Background = UiColor.Brush(_cfg.Widget.Background, Math.Max(_cfg.Widget.BackgroundOpacity, 0.14)),
            BorderBrush = UiColor.Brush(_cfg.Widget.BorderColor, Math.Max(_cfg.Widget.BorderOpacity, 0.40)),
            BorderThickness = new Thickness(Math.Max(1, _cfg.Widget.BorderThickness)),
            CornerRadius = new CornerRadius(_cfg.Widget.CornerRadius),
        };

        // 预览按真实比例缩进外边距，保证「框之间留多少空」所见即所得
        var inset = Math.Max(0, _cfg.Widget.BoxMargin) * PreviewScale / 2;
        Canvas.SetLeft(visual, m.Left(w.Col) + inset);
        Canvas.SetTop(visual, m.Top(w.Row) + inset);
        visual.Width = Math.Max(1, m.Width(w.ColSpan) - inset * 2);
        visual.Height = Math.Max(1, m.Height(w.RowSpan) - inset * 2);

        var handle = new Handle { Widget = w, Visual = visual, Label = label };

        visual.PointerPressed += (s, e) => BeginMove(handle, visual, e);
        grip.PointerPressed += (s, e) =>
        {
            e.Handled = true; // 不让缩放同时触发移动
            BeginResize(handle, visual, e);
        };

        return handle;
    }

    private string WidgetText(WidgetInstance w)
    {
        var names = w.Apps
            .Select(id => _apps.Apps.FirstOrDefault(a => a.Id == id)?.Name ?? id)
            .ToList();
        return $"{w.Id}  {w.ColSpan}×{w.RowSpan}\n{(names.Count > 0 ? string.Join(", ", names) : "（无应用）")}";
    }

    private void BeginMove(Handle handle, FrameworkElement visual, PointerRoutedEventArgs e)
    {
        if (_metrics == null) return;
        var metrics = _metrics;
        _ = visual.CapturePointer(e.Pointer);

        var start = e.GetCurrentPoint(_stage).Position;
        var originCol = handle.Widget.Col;
        var originRow = handle.Widget.Row;

        void OnMove(object? _, PointerRoutedEventArgs ev)
        {
            var pos = ev.GetCurrentPoint(_stage).Position;
            var dc = (int)Math.Round((pos.X - start.X) / metrics.CellSize);
            var dr = (int)Math.Round((pos.Y - start.Y) / metrics.CellSize);

            TryApply(handle, originCol + dc, originRow + dr, handle.Widget.ColSpan, handle.Widget.RowSpan);
        }

        void OnUp(object? _, PointerRoutedEventArgs ev)
        {
            visual.ReleasePointerCaptures();
            visual.PointerMoved -= OnMove;
            visual.PointerReleased -= OnUp;
            visual.PointerCanceled -= OnUp;
        }

        visual.PointerMoved += OnMove;
        visual.PointerReleased += OnUp;
        visual.PointerCanceled += OnUp;
    }

    private void BeginResize(Handle handle, FrameworkElement visual, PointerRoutedEventArgs e)
    {
        if (_metrics == null) return;
        var metrics = _metrics;
        visual.CapturePointer(e.Pointer);

        var start = e.GetCurrentPoint(_stage).Position;
        var originSpanX = handle.Widget.ColSpan;
        var originSpanY = handle.Widget.RowSpan;

        void OnMove(object? _, PointerRoutedEventArgs ev)
        {
            var pos = ev.GetCurrentPoint(_stage).Position;
            var dc = (int)Math.Round((pos.X - start.X) / metrics.CellSize);
            var dr = (int)Math.Round((pos.Y - start.Y) / metrics.CellSize);

            TryApply(handle, handle.Widget.Col, handle.Widget.Row,
                Math.Max(1, originSpanX + dc), Math.Max(1, originSpanY + dr));
        }

        void OnUp(object? _, PointerRoutedEventArgs ev)
        {
            visual.ReleasePointerCaptures();
            visual.PointerMoved -= OnMove;
            visual.PointerReleased -= OnUp;
            visual.PointerCanceled -= OnUp;
        }

        visual.PointerMoved += OnMove;
        visual.PointerReleased += OnUp;
        visual.PointerCanceled += OnUp;
    }

    /// <summary>越界或与他人重叠则不动（回弹），由 TryApply 保证规则。</summary>
    private void TryApply(Handle handle, int col, int row, int spanX, int spanY)
    {
        if (_metrics == null) return;
        var m = _metrics;

        if (!m.Fits(col, row, spanX, spanY)) return;

        if (_widgets.Any(other =>
                !ReferenceEquals(other, handle.Widget)
                && Overlaps(col, row, spanX, spanY, other)))
            return;

        handle.Widget.Col = col;
        handle.Widget.Row = row;
        handle.Widget.ColSpan = spanX;
        handle.Widget.RowSpan = spanY;

        var inset = Math.Max(0, _cfg.Widget.BoxMargin) * PreviewScale / 2;
        Canvas.SetLeft(handle.Visual, m.Left(col) + inset);
        Canvas.SetTop(handle.Visual, m.Top(row) + inset);
        handle.Visual.Width = Math.Max(1, m.Width(spanX) - inset * 2);
        handle.Visual.Height = Math.Max(1, m.Height(spanY) - inset * 2);
        handle.Label.Text = WidgetText(handle.Widget);

        SomethingChanged?.Invoke();
    }

    private static bool Overlaps(int col, int row, int spanX, int spanY, WidgetInstance other)
        => col < other.Col + other.ColSpan
           && col + spanX > other.Col
           && row < other.Row + other.RowSpan
           && row + spanY > other.Row;

    public void AddWidget()
    {
        var id = "w" + Guid.NewGuid().ToString("N")[..4];
        var candidate = new WidgetInstance { Id = id, Col = 0, Row = 0, ColSpan = 1, RowSpan = 1, Apps = { } };

        // 找一个空位（从左到右、从上到下）
        var metrics = _metrics;
        if (metrics != null)
        {
            for (var r = 0; r < metrics.Rows; r++)
            {
                for (var c = 0; c < metrics.Columns; c++)
                {
                    candidate.Col = c;
                    candidate.Row = r;
                    if (_widgets.All(w => !Overlaps(c, r, 1, 1, w)))
                    {
                        _widgets.Add(candidate);
                        Render();
                        SomethingChanged?.Invoke();
                        return;
                    }
                }
            }
        }

        _widgets.Add(candidate);
        Render();
        SomethingChanged?.Invoke();
    }
}
