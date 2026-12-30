using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>在动态行列确定后处理行标题隐藏和同带矩阵的横向位置，不在导出器中重复移动对象。</summary>
internal static class MatrixPlacement
{
    /// <summary>按网格占用位置去除标题列，包含跨行合并、标题行和底部汇总。实际分组键与聚合结果不变。</summary>
    /// <param name="table">已经完成分组与合并的表格。</param>
    /// <param name="token">对大表的取消令牌。</param>
    internal static void HideHeaders(TableLayoutContent table, CancellationToken token)
    {
        int hidden = table.HeaderColumnCount;
        if (hidden == 0 || table.MatrixColumnSizes.Count <= hidden) return;
        var positions = TableLayoutPositioner.PlaceCells(table, table.MatrixColumnSizes.Count, token);
        for (int row = 0; row < table.Rows.Count; row++)
        {
            token.ThrowIfCancellationRequested();
            var visible = new List<TableLayoutCell>();
            foreach (var (cell, column) in positions[row])
            {
                if (column + cell.ColumnSpan <= hidden) continue;
                if (column < hidden) cell.ColumnSpan -= hidden - column;
                visible.Add(cell);
            }
            table.Rows[row].Cells = visible;
        }
        table.HeaderColumnCount = 0;
        table.MatrixColumnSizes.RemoveRange(0, hidden);
        if (table.ColumnWidths.Count > 0) table.ColumnWidths.RemoveRange(0, hidden);
    }

    /// <summary>在同一水平位置的相邻矩阵之间保留设计间距。根据前一矩阵最终宽度移动后一个，支持多矩阵连续跟随。</summary>
    /// <param name="definitions">报表带按设计顺序保存的组件。</param>
    /// <param name="components">前一个组件已经按实际数据展开的布局。</param>
    internal static void FollowPrevious(IReadOnlyList<ReportComponent> definitions, IReadOnlyList<LayoutComponent> components)
    {
        for (int index = 1; index < definitions.Count; index++)
        {
            if (definitions[index] is not MatrixObject { FollowPreviousMatrix: true } current ||
                definitions[index - 1] is not MatrixObject previous || Math.Abs(previous.Top - current.Top) > .01 ||
                !components[index - 1].IsVisible) continue;
            double gap = current.Left - previous.Left - previous.Width;
            var bounds = components[index - 1].Bounds;
            components[index].Bounds = components[index].Bounds with { Left = bounds.Left + bounds.Width + gap };
        }
    }
}
