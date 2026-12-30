using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在矩阵自动测量完成后生成占比条及迷你趋势图。以普通矢量组件进入统一分页、预览及打印管线。</summary>
internal static class MatrixInlineGraphics
{
    /// <summary>沿合并后的真实逻辑列定位图形，不再读取业务数据。</summary>
    /// <param name="table">已组装完整的逻辑网格。</param>
    /// <param name="width">本次布局确定的总宽。</param>
    /// <param name="settings">进度条颜色等显示选项。</param>
    /// <param name="token">本次布局的取消令牌。</param>
    internal static void Apply(TableLayoutContent table, double width, MatrixAdvancedOptions settings, CancellationToken token)
    {
        var widths = table.ResolveColumnWidths(width);
        var positions = TableLayoutPositioner.PlaceCells(table, widths.Count, token);
        for (int row = 0; row < positions.Count; row++)
        foreach (var (cell, column) in positions[row])
        {
            token.ThrowIfCancellationRequested();
            double height = table.Rows[row].Height;
            double available = widths[column];
            if (available <= 0 || height <= 0) continue;
            if (cell.MatrixProgress is > 0)
            {
                double filled = Math.Clamp(cell.MatrixProgress.Value, 0, 1) * available;
                cell.Components = [.. cell.Components, new LayoutComponent
                {
                    SourceName = "MatrixProgress", ComponentKind = nameof(ShapeObject),
                    Bounds = new(0, height * .83, filled, height * .15),
                    Content = new ShapeLayoutContent { Kind = ShapeKind.Rectangle, FillColor = settings.ProgressColor, StrokeWidth = 0 },
                }];
            }
            if (cell.MatrixTrend is { Count: > 0 } values)
                cell.Components = [.. cell.Components, .. Trend(values, available, height, token)];
        }
    }

    /// <summary>根据列内最小值与最大值归一化趋势，等值序列落于中线。按物理分辨率对超长序列等距取点。</summary>
    /// <param name="values">按原始记录顺序排列的有限值。</param>
    /// <param name="width">实际列宽，单位毫米。</param>
    /// <param name="height">趋势行高，单位毫米。</param>
    /// <param name="token">按折线段响应取消。</param>
    /// <returns>相对单元格左上角定位的线段。</returns>
    private static IEnumerable<LayoutComponent> Trend(IReadOnlyList<double> values, double width, double height, CancellationToken token)
    {
        double min = values.Min(), max = values.Max();
        double span = max - min;
        if (!double.IsFinite(span)) throw new ReportLayoutException("矩阵迷你图的数值范围过大。");
        int count = Math.Clamp(values.Count, 2, Math.Clamp((int)Math.Ceiling(width * 12), 2, 4096));
        double dx = width * .92 / (count - 1);
        double previous = 0;
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int index = (int)((long)i * (values.Count - 1) / (count - 1));
            double current = height * (span > 0 ? .08 + .84 * (max - values[index]) / span : .5);
            if (i > 0)
                yield return new LayoutComponent
                {
                    SourceName = "MatrixTrend", ComponentKind = nameof(LineObject),
                    Bounds = new(width * .04 + dx * (i - 1), Math.Min(previous, current), dx, Math.Abs(current - previous)),
                    Content = new LineLayoutContent { Color = "#386CA6", StrokeWidth = 1.2, Reverse = previous > current },
                };
            previous = current;
        }
    }
}
