namespace ArtsReport.Layout;

/// <summary>按最终页面顺序分配表格分页副本的结构化原值；不改变文字、几何、格式或业务值相等的独立记录。</summary>
internal static class TablePaginationValueOwnership
{
    /// <summary>在所有TotalPages布局遍次结束后执行。状态只属于本次文档，不跨报表/请求共享。</summary>
    internal static void Apply(ReportLayoutDocument document, CancellationToken cancellationToken)
    {
        HashSet<object> owners = new(ReferenceEqualityComparer.Instance);
        foreach (var page in document.Pages)
            foreach (var band in page.Bands)
            {
                // 显式栈保持渲染遍历顺序，深容器不增加调用栈深度。
                Stack<LayoutComponent> pending = new(band.Components.AsEnumerable().Reverse());
                while (pending.TryPop(out var component))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!component.IsVisible) continue;
                    if (component.Content is TableLayoutContent table) AssignTable(table, owners, cancellationToken);
                    IEnumerable<LayoutComponent> children = component.Content switch
                    {
                        ContainerLayoutContent container => container.Components,
                        SubreportLayoutContent subreport => subreport.ExpandedComponents,
                        _ => [],
                    };
                    foreach (var child in children.Reverse()) pending.Push(child);
                }
            }
    }

    /// <summary>先解除重复行/格的可变别名，再按源身份选择第一个完整原值或可推断文字；空占位与文本边界不抢占原值。</summary>
    private static void AssignTable(TableLayoutContent table, HashSet<object> owners, CancellationToken cancellationToken)
    {
        List<TableLayoutRow> rows = [];
        foreach (var source in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = source.CloneForPagination(cancellationToken);
            foreach (var cell in row.Cells)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool typed = cell.NumericValue is not null || cell.DateTimeValue is not null || cell.TimeSpanValue is not null;
                if (!typed && (cell.PreserveText || cell.Text.Length == 0)) continue;
                if (owners.Add(cell.PaginationValueOrigin!)) continue;
                cell.NumericValue = null; cell.DateTimeValue = null; cell.TimeSpanValue = null;
                // 后续“12.5”仍然显示，但XLSX不能从显示文本猜出第二笔数字、日期或布尔值。
                cell.PreserveText = true;
            }
            rows.Add(row);
        }
        table.Rows = rows;
    }
}
