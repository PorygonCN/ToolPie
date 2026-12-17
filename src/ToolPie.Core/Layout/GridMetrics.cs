namespace ToolPie.Core.Layout;

/// <summary>
/// 方格画布的度量：格子边长由可用宽除以列数得出，铺不满的余量成为窗口内边框。
/// 全部以「有效像素」计算，单位为 double。
/// 格子之间可设固定间距（CellGap）：Left/Top 与 Width/Height 都把间距计入，
/// 使分组/组件落在同一套带间隙的网格上——所有框左缘对齐、框间距离恒等于间距。
/// </summary>
public sealed record GridMetrics
(
    int Columns,
    int Rows,
    double CellSize,
    double CellGap,
    double PadLeft,
    double PadTop
)
{
    public double Left(int col) => PadLeft + col * (CellSize + CellGap);
    public double Top(int row) => PadTop + row * (CellSize + CellGap);
    public double Width(int cols) => cols * CellSize + (cols - 1) * CellGap;
    public double Height(int rows) => rows * CellSize + (rows - 1) * CellGap;

    /// <summary>网格内容区右/下边界（最后一列/行的右/下缘）。注意 ≠ Left(Columns)/Top(Rows)：
    /// 后者会多出 1 个 CellGap——网格线与组件共用这套内容边界才能做到四边边距一致。</summary>
    public double ContentRight => PadLeft + Width(Columns);
    public double ContentBottom => PadTop + Height(Rows);

    public bool Fits(int col, int row, int colSpan, int rowSpan)
        => col >= 0 && row >= 0
           && colSpan >= 1 && rowSpan >= 1
           && col + colSpan <= Columns
           && row + rowSpan <= Rows;

    /// <param name="availWidth">可用宽度（有效像素）。</param>
    /// <param name="availHeight">可用高度（有效像素）。</param>
    /// <param name="desiredColumns">配置里的列数。</param>
    /// <param name="cellMinSize">格子最小边长，装不下时自动减列。</param>
    /// <param name="paddingMode">center / top / left：余量分配方式。</param>
    /// <param name="cellGap">格子之间的固定间距（≥0），单元格按列数随之缩放。</param>
    public static GridMetrics Compute(
        double availWidth,
        double availHeight,
        int desiredColumns,
        int cellMinSize,
        string paddingMode = "center",
        double cellGap = 0)
    {
        desiredColumns = Math.Max(1, desiredColumns);
        cellMinSize = Math.Max(1, cellMinSize);
        cellGap = Math.Max(0, cellGap);

        // n 列的最小横向占用 = n*cellMin + (n-1)*gap ≤ avail
        // ⇔ n ≤ (avail + gap) / (cellMin + gap)，据此求出能放下的最大列数
        var maxByMinSize = (int)Math.Floor((availWidth + cellGap) / (cellMinSize + cellGap));
        var columns = Math.Clamp(Math.Min(desiredColumns, maxByMinSize), 1, int.MaxValue);

        var cellSize = Math.Max(1, Math.Floor((availWidth - (columns - 1) * cellGap) / columns));
        var rows = Math.Max(1, (int)Math.Floor((availHeight + cellGap) / (cellSize + cellGap)));

        var leftoverW = Math.Max(0, availWidth - (columns * cellSize + (columns - 1) * cellGap));
        var leftoverH = Math.Max(0, availHeight - (rows * cellSize + (rows - 1) * cellGap));

        double padLeft, padTop;
        switch (paddingMode?.ToLowerInvariant())
        {
            case "left":
                padLeft = 0;
                padTop = 0;
                break;
            case "top":
                padLeft = leftoverW / 2;
                padTop = 0;
                break;
            default: // center
                padLeft = leftoverW / 2;
                padTop = leftoverH / 2;
                break;
        }

        return new GridMetrics(columns, rows, cellSize, cellGap, padLeft, padTop);
    }

    /// <summary>格子边长驱动的度量：以「格子边长」为锚点，列数 = 可用宽 / 边长向下取整（行数同理）。
    /// 不设额外下限：无间距时格子恰等于配置边长（FHD→12 列、4K→24 列），有间距时各屏一致地略小，
    /// 任何分辨率下格子视觉大小一致。可设的只有 cellSize，Columns/Rows 都是派生的。</summary>
    /// <param name="availWidth">可用宽度（有效像素）。</param>
    /// <param name="availHeight">可用高度（有效像素）。</param>
    /// <param name="cellSize">格子边长锚点（有效像素，40-400）。</param>
    /// <param name="paddingMode">center / top / left：余量分配方式。</param>
    /// <param name="cellGap">格子之间的固定间距（≥0），单元格之间自然让出间距。</param>
    public static GridMetrics ComputeFromCellSize(
        double availWidth,
        double availHeight,
        int cellSize,
        string paddingMode = "center",
        double cellGap = 0)
    {
        cellSize = Math.Clamp(cellSize, 40, 400);
        cellGap = Math.Max(0, cellGap);

        // 列数 = 可用宽 / 格子边长（向下取整、夹到 [1, 200]）；Compute 的 cellMinSize 传 1
        // 表示「不另设下限」，列数完全由边长锚点决定，不会被子收紧逻辑改少。
        var columns = Math.Clamp((int)Math.Floor(Math.Max(availWidth, 0) / cellSize), 1, 200);
        return Compute(availWidth, availHeight, columns, 1, paddingMode, cellGap);
    }
}