using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;

namespace ToolPie.Views;

/// <summary>方格画布：计算格子度量后把组件按格数摆放到位。
/// 支持长按拖动组件换位（释放后经 PersistLayout 落盘 + 网格吸附）。</summary>
public sealed class CanvasHost : UserControl
{
    private readonly WindowConfig _cfg;
    private readonly AppsConfig _apps;
    private readonly IReadOnlyList<WidgetInstance> _widgets;
    private readonly Action? _persist;
    private readonly Canvas _stage = new();
    private readonly Dictionary<LauncherWidget, WidgetInstance> _byUi = new();
    private GridMetrics? _metrics;

    public GridMetrics? Metrics => _metrics;

    public event Action? CloseRequested;
    public event Action? WidgetClicked;

    public CanvasHost(WindowConfig cfg, AppsConfig apps, IReadOnlyList<WidgetInstance> widgets, Action? persist = null)
    {
        _cfg = cfg;
        _apps = apps;
        _widgets = widgets;
        _persist = persist;

        Content = _stage;
        // 面板底色：盖在毛玻璃之上，颜色与浓度都来自配置（0 = 只剩毛玻璃）
        Background = BuildBackground();
        SizeChanged += (_, _) => Render();
        Loaded += (_, _) => Render();
    }

    public void Render()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var m = GridMetrics.Compute(
            ActualWidth, ActualHeight,
            _cfg.Canvas.Columns, _cfg.Canvas.CellMinSize, _cfg.Canvas.PaddingMode);

        _metrics = m;
        Log.Write($"canvas metrics: avail={ActualWidth:0.}x{ActualHeight:0.} columns={m.Columns} rows={m.Rows} cell={m.CellSize:0.} pad=({m.PadLeft:0.},{m.PadTop:0.})");

        _stage.Children.Clear();
        _byUi.Clear();

        if (_cfg.Overlay.ShowGridLines) DrawGridLines(m);

        foreach (var w in _widgets)
        {
            if (!m.Fits(w.Col, w.Row, w.ColSpan, w.RowSpan))
            {
                Log.Write($"widget '{w.Id}' out of grid: col={w.Col} row={w.Row} span={w.ColSpan}x{w.RowSpan}, grid={m.Columns}x{m.Rows}");
                continue;
            }

            var apps = ResolveApps(w);
            var widget = new LauncherWidget(w, apps, m.CellSize, _cfg, () => CloseRequested?.Invoke());

            // 长按拖动：实时吸附网格移动，释放后落盘
            widget.MoveDrag += OnMoveDrag;
            widget.MoveEnd += OnMoveEnd;
            widget.AppsReordered += SaveLayout;
            _byUi[widget] = w;

            // 外边距：每侧缩进一半，相邻框之间的视觉间距正好等于 BoxMargin
            var inset = Math.Max(0, _cfg.Widget.BoxMargin) / 2;

            Canvas.SetLeft(widget, m.Left(w.Col) + inset);
            Canvas.SetTop(widget, m.Top(w.Row) + inset);
            widget.Width = Math.Max(1, m.Width(w.ColSpan) - inset * 2);
            widget.Height = Math.Max(1, m.Height(w.RowSpan) - inset * 2);
            _stage.Children.Add(widget);

            Log.Write($"placed widget '{w.Id}' {w.ColSpan}x{w.RowSpan} at ({m.Left(w.Col) + inset:0.},{m.Top(w.Row) + inset:0.}) size={widget.Width:0.}x{widget.Height:0.} apps={apps.Count}");
        }
    }

    // ==================== 长按拖拽组件移动 ====================

    private LauncherWidget? _dragging;
    private Windows.Foundation.Point _dragOffset;   // 按下时指针相对组件左上角的偏移
    private bool _haveDragOffset;

    /// <summary>拖动中：自由跟随指针（组件左上角 = 指针位置 − 按下时偏移），不做网格吸附，保持按下瞬间的相对关系。</summary>
    private void OnMoveDrag(LauncherWidget wig, Windows.Foundation.Point local)
    {
        var m = _metrics;
        if (m == null || !_byUi.TryGetValue(wig, out var w)) return;

        // 第一次采样即按下时的相对偏移：此前组件未移动，local 恰好等于偏移量
        if (!_haveDragOffset || !ReferenceEquals(_dragging, wig))
        {
            _dragging = wig;
            _haveDragOffset = true;
            _dragOffset = local;
        }

        var origin = wig.TransformToVisual(_stage).TransformPoint(new Windows.Foundation.Point(0, 0));
        Canvas.SetLeft(wig, origin.X + local.X - _dragOffset.X);
        Canvas.SetTop(wig, origin.Y + local.Y - _dragOffset.Y);
    }

    /// <summary>松手：把自由位置吸附到最近格（越界/与他人重叠则就近找空格），写回配置并落盘。</summary>
    private void OnMoveEnd(LauncherWidget wig)
    {
        _haveDragOffset = false;
        _dragging = null;

        var m = _metrics;
        if (m == null || !_byUi.TryGetValue(wig, out var w)) return;

        var inset = Math.Max(0, _cfg.Widget.BoxMargin) / 2;
        var col = (int)Math.Round((Canvas.GetLeft(wig) - m.PadLeft - inset) / m.CellSize);
        var row = (int)Math.Round((Canvas.GetTop(wig) - m.PadTop - inset) / m.CellSize);

        if (!m.Fits(col, row, w.ColSpan, w.RowSpan)
            || _widgets.Any(o => !ReferenceEquals(o, w) && Overlaps(col, row, w.ColSpan, w.RowSpan, o)))
        {
            var fallback = FindFreeSlot(col, row, w.ColSpan, w.RowSpan, w);
            if (fallback == null) return;   // 整个画布都放不下：保持原样
            (col, row) = fallback.Value;
        }

        w.Col = col;
        w.Row = row;
        Canvas.SetLeft(wig, m.Left(col) + inset);
        Canvas.SetTop(wig, m.Top(row) + inset);
        SaveLayout();
    }

    private void SaveLayout() => _persist?.Invoke();

    private static bool Overlaps(int col, int row, int spanX, int spanY, WidgetInstance other)
        => col < other.Col + other.ColSpan
           && col + spanX > other.Col
           && row < other.Row + other.RowSpan
           && row + spanY > other.Row;

    /// <summary>从目标格开始按距离螺旋向外，找第一个空着且放得下的格子。</summary>
    private (int col, int row)? FindFreeSlot(int col, int row, int spanX, int spanY, WidgetInstance self)
    {
        var m = _metrics;
        if (m == null) return null;

        for (var radius = 0; radius <= Math.Max(m.Columns, m.Rows); radius++)
        {
            for (var dc = -radius; dc <= radius; dc++)
            {
                for (var dr = -radius; dr <= radius; dr++)
                {
                    // 只扫当前半径的边，避免重复
                    if (Math.Max(Math.Abs(dc), Math.Abs(dr)) != radius) continue;

                    var c = col + dc;
                    var r = row + dr;
                    if (!m.Fits(c, r, spanX, spanY)) continue;
                    if (_widgets.Any(o => !ReferenceEquals(o, self) && Overlaps(c, r, spanX, spanY, o))) continue;
                    return (c, r);
                }
            }
        }
        return null;
    }

    private List<AppEntry> ResolveApps(WidgetInstance w)
        => w.Apps
            .Select(id => _apps.Apps.FirstOrDefault(a => a.Id == id))
            .Where(a => a != null)
            .Cast<AppEntry>()
            .ToList();

    /// <summary>底色画刷：开晕影时用径向渐变（中心透、四周渐深），否则平色。</summary>
    private Brush BuildBackground()
    {
        var o = _cfg.Overlay;
        var inner = UiColor.Parse(o.Background, o.BackgroundOpacity);

        if (!o.Vignette || o.VignetteStrength <= 0)
            return new SolidColorBrush(inner);

        var edge = UiColor.Parse(o.Background, Math.Min(1, o.BackgroundOpacity + o.VignetteStrength));

        var brush = new RadialGradientBrush
        {
            Center = new Windows.Foundation.Point(0.5, 0.5),
            GradientOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RadiusX = 0.75,
            RadiusY = 0.75,
        };

        // GradientStops 是只读集合，只能往里加
        brush.GradientStops.Add(new GradientStop { Color = inner, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = inner, Offset = 0.55 });
        brush.GradientStops.Add(new GradientStop { Color = edge, Offset = 1 });

        return brush;
    }

    private void DrawGridLines(GridMetrics m)
    {
        var count = Math.Max(1, m.Columns);
        for (var i = 0; i <= count; i++)
        {
            var line = new Line
            {
                X1 = m.Left(i),                 Y1 = m.Top(0), X2 = m.Left(i), Y2 = m.Top(m.Rows),
                Stroke = UiColor.Brush(_cfg.Overlay.GridLineColor, _cfg.Overlay.GridLineOpacity),
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }

        for (var j = 0; j <= m.Rows; j++)
        {
            var line = new Line
            {
                X1 = m.Left(0), Y1 = m.Top(j), X2 = m.Left(m.Columns), Y2 = m.Top(j),
                Stroke = UiColor.Brush(_cfg.Overlay.GridLineColor, _cfg.Overlay.GridLineOpacity),
                StrokeThickness = 1,
            };
            _stage.Children.Add(line);
        }
    }
}
