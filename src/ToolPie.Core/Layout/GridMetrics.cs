namespace ToolPie.Core.Layout;

/// <summary>
/// 方格画布的度量：格子边长由可用宽除以列数得出，铺不满的余量成为窗口内边框。
/// 全部以「有效像素」计算，单位为 double。
/// </summary>
public sealed record GridMetrics
(
    int Columns,
    int Rows,
    double CellSize,
    double PadLeft,
    double PadTop
)
{
    public double Left(int col) => PadLeft + col * CellSize;
    public double Top(int row) => PadTop + row * CellSize;
    public double Width(int cols) => cols * CellSize;
    public double Height(int rows) => rows * CellSize;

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
    public static GridMetrics Compute(
        double availWidth,
        double availHeight,
        int desiredColumns,
        int cellMinSize,
        string paddingMode = "center")
    {
        desiredColumns = Math.Max(1, desiredColumns);
        cellMinSize = Math.Max(1, cellMinSize);

        // 格子不能小于最小边长，因此必要时减列
        var maxByMinSize = (int)Math.Floor(availWidth / cellMinSize);
        var columns = Math.Clamp(Math.Min(desiredColumns, maxByMinSize), 1, int.MaxValue);

        var cellSize = Math.Floor(availWidth / columns);
        var rows = Math.Max(1, (int)Math.Floor(availHeight / cellSize));

        var leftoverW = Math.Max(0, availWidth - columns * cellSize);
        var leftoverH = Math.Max(0, availHeight - rows * cellSize);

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

        return new GridMetrics(columns, rows, cellSize, padLeft, padTop);
    }
}
