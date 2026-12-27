using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在行列分页和报表带定位结束后，把已求值的单元格子对象放到表格所在的坐标系中。</summary>
internal static class TableCellComponentLayout
{
    /// <summary>判断是否需要比较自动尺寸调整前后的单元格区域，固定左上角的普通对象无需额外计算。</summary>
    /// <param name="source">普通表格的设计模型，不含覆盖格的求值内容。</param>
    /// <returns>至少有一个子项依赖父格大小时返回真。</returns>
    internal static bool NeedsArrangement(TableObject source) => source.Rows.Exists(row =>
        row.Cells.Exists(cell => cell.Components.Exists(child => child.Dock != ReportDockStyle.None || child.GrowToBottom
            || child.Anchor != (ReportAnchorStyles.Left | ReportAnchorStyles.Top))));

    /// <summary>在切片前按合并格的完整设计尺寸与运行尺寸应用锚定、停靠和底部延伸，避免每个片段重复拉伸对象。</summary>
    /// <param name="source">提供子项锚定规则及设计行高的表格。</param>
    /// <param name="owner">已完成自动尺寸计算的表格组件。</param>
    /// <param name="designWidths">自动列宽调整前各逻辑列的毫米宽度。</param>
    /// <param name="token">准备任务的取消令牌。</param>
    internal static void Arrange(TableObject source, LayoutComponent owner, IReadOnlyList<double> designWidths, CancellationToken token)
    {
        var table = (TableLayoutContent)owner.Content!;
        var widths = table.ResolveColumnWidths(owner.Bounds.Width);
        var positions = TableLayoutPositioner.PlaceCells(table, widths.Count, token);
        for (int row = 0; row < positions.Count; row++)
        {
            for (int index = 0; index < positions[row].Count; index++)
            {
                var (cell, column) = positions[row][index];
                if (cell.Components.Count == 0) continue;
                token.ThrowIfCancellationRequested();
                var children = cell.Components.ToList();
                double designHeight = source.Rows.Skip(row).Take(cell.RowSpan).Sum(item => item.Height);
                double height = table.Rows.Skip(row).Take(cell.RowSpan).Sum(item => item.Height);
                ReportComponentLayoutFactory.ApplyAnchorAndDock(source.Rows[row].Cells[index].Components, children, 0, 0,
                    designWidths.Skip(column).Take(cell.ColumnSpan).Sum(), designHeight,
                    widths.Skip(column).Take(cell.ColumnSpan).Sum(), height);
                ReportComponentLayoutFactory.ApplyGrowToBottom(children, 0, height);
                cell.Components = children;
            }
        }
    }

    /// <summary>在表格之后、后续同级对象之前绘制子对象。嵌套表格保留父容器坐标，避免重复叠加外层偏移。</summary>
    /// <param name="siblings">同一报表带、容器或内联子报表中的布局对象。</param>
    /// <param name="token">准备任务的取消令牌。</param>
    internal static void Expand(List<LayoutComponent> siblings, CancellationToken token)
    {
        for (int index = siblings.Count - 1; index >= 0; index--)
        {
            token.ThrowIfCancellationRequested();
            var owner = siblings[index];
            switch (owner.Content)
            {
                case ContainerLayoutContent container:
                    Expand(container.Components, token);
                    break;
                case SubreportLayoutContent subreport:
                    Expand(subreport.ExpandedComponents, token);
                    break;
                case TableLayoutContent { IsMatrix: false } table
                    when table.Rows.Any(row => row.Cells.Any(cell => cell.Components.Count != 0)):
                    siblings.InsertRange(index + 1, Position(owner, table, token));
                    break;
            }
        }
    }

    /// <summary>按实际行高及跨行占位后的逻辑列定位，合并区域的左上角与正文留白无关。</summary>
    /// <param name="owner">已完成分栏、分页与停靠的表格片段。</param>
    /// <param name="table">片段当前的表格内容。</param>
    /// <param name="token">准备任务的取消令牌。</param>
    /// <returns>保持单元格内声明顺序并继承表格输出限制的独立组件。</returns>
    private static List<LayoutComponent> Position(LayoutComponent owner, TableLayoutContent table, CancellationToken token)
    {
        var widths = table.ResolveColumnWidths(owner.Bounds.Width);
        var positions = TableLayoutPositioner.PlaceCells(table, widths.Count, token);
        var left = new double[widths.Count + 1];
        left[0] = owner.Bounds.Left;
        for (int column = 0; column < widths.Count; column++)
            left[column + 1] = left[column] + widths[column];

        List<LayoutComponent> result = [];
        double top = owner.Bounds.Top;
        for (int row = 0; row < positions.Count; row++)
        {
            foreach (var (cell, column) in positions[row])
            {
                foreach (var child in cell.Components)
                {
                    token.ThrowIfCancellationRequested();
                    var bounds = child.Bounds;
                    var copy = child.CopyAt(bounds with { Left = left[column] + bounds.Left, Top = top + bounds.Top });
                    copy.IsTableCellComponent = true;
                    copy.IsVisible &= owner.IsVisible;
                    copy.Printable &= owner.Printable;
                    copy.Exportable &= owner.Exportable;
                    result.Add(copy);
                }
            }
            top += table.Rows[row].Height;
        }
        return result;
    }

    /// <summary>以对象左上角决定跨页合并格中不可拆对象的归属，落在分界线上的对象归后段，重复表头仍随表头重绘。</summary>
    /// <param name="cell">已克隆的单元格片段，原始格与其他片段不受影响。</param>
    /// <param name="horizontal">为真时按列切分，否则按行切分。</param>
    /// <param name="range">片段相对原格的起点和终点，单位为毫米。空端点表示首段或末段，保留越界对象。</param>
    /// <param name="token">分页取消令牌。</param>
    internal static void Slice(TableLayoutCell cell, bool horizontal, (double? Start, double? End) range, CancellationToken token)
    {
        List<LayoutComponent> children = [];
        foreach (var child in cell.Components)
        {
            token.ThrowIfCancellationRequested();
            var bounds = child.Bounds;
            double position = horizontal ? bounds.Left : bounds.Top;
            // 抵消原生单位换算和逐列累加在边界上产生的浮点误差。
            if (position + .000001 < range.Start || position + .000001 >= range.End) continue;
            double offset = position - (range.Start ?? 0);
            children.Add(child.CopyAt(horizontal ? bounds with { Left = offset } : bounds with { Top = offset }));
        }
        cell.Components = children;
    }
}
