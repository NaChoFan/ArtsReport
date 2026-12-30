using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>以各自分组的第一条原始记录求值轴标题内的图片。排序仅改变键顺序，不改变字段取值来源。</summary>
    /// <param name="result">带实际行列的原始网格，后续分页统一展开格内组件。</param>
    /// <param name="matrix">提供单层行列标题原型。</param>
    /// <param name="rowKeys">按显示顺序排列的行键及记录。</param>
    /// <param name="columnKeys">按显示顺序排列的列键及记录。</param>
    /// <param name="options">使用普通图片的字段和关系求值服务。</param>
    /// <param name="sourceName">矩阵实际绑定表的内部名称。</param>
    private static void ApplyHeaderPictures(TableLayoutContent result, MatrixObject matrix,
        IReadOnlyList<DimensionKey> rowKeys, IReadOnlyList<DimensionKey> columnKeys, ReportLayoutOptions options, string sourceName)
    {
        var appearance = matrix.Appearance;
        if (appearance is null || result.HeaderColumnCount != 1 || result.HeaderRowCount != 1) return;
        var columnHeader = appearance.Headers.FirstOrDefault()?.Detail;
        var rowHeader = appearance.Detail.RowHeaders.FirstOrDefault();
        if (columnHeader?.Components.Count is not > 0 && rowHeader?.Components.Count is not > 0) return;

        // 原生图片矩阵按同一批行横向铺满后再换下一批行，两侧重复相同的标题图片。
        // 这里只改变准备结果的面板顺序，普通交叉表继续使用原有的纵向优先规则。
        if (matrix.UseNativeCorner && matrix.Advanced is null)
            result.HorizontalPageOrder = ReportTablePageOrder.AcrossThenDown;
        var factory = new ReportComponentLayoutFactory();
        var context = options.ExecutionContext;
        var saved = (context.CurrentRow, context.CurrentDataSourceName, context.FooterRows);
        try
        {
            context.CurrentDataSourceName = sourceName;
            context.FooterRows = null;
            if (columnHeader?.Components.Count > 0)
                for (int i = 0; i < columnKeys.Count; i++)
                {
                    context.CurrentRow = columnKeys[i].FirstRow;
                    AttachPictures(result.Rows[0].Cells[i + 1], columnHeader, factory, options);
                }
            if (rowHeader?.Components.Count > 0)
                for (int i = 0; i < rowKeys.Count; i++)
                {
                    context.CurrentRow = rowKeys[i].FirstRow;
                    AttachPictures(result.Rows[i + 1].Cells[0], rowHeader, factory, options);
                }
        }
        finally
        {
            // 图片取值失败或取消时也不能让外层数据带看到该矩阵的记录。
            (context.CurrentRow, context.CurrentDataSourceName, context.FooterRows) = saved;
        }
    }

    /// <summary>统一使用普通字段图片布局。禁止以矩阵角色绕开单元格的组件类型限制。</summary>
    /// <param name="cell">接收已求值图片的动态标题格。</param>
    /// <param name="prototype">只包含一个或多个字段图片的标题原型。</param>
    /// <param name="factory">本次矩阵布局共用的组件工厂。</param>
    /// <param name="options">当前矩阵行或列的代表记录和取消令牌。</param>
    /// <exception cref="ReportLayoutException">标题原型包含其他组件或图片来源。</exception>
    private static void AttachPictures(TableLayoutCell cell, TableCell prototype, ReportComponentLayoutFactory factory, ReportLayoutOptions options)
    {
        options.RuntimeCancellationToken.ThrowIfCancellationRequested();
        if (prototype.Components.Any(item => item is not PictureObject || !TableCell.SupportsComponent(item)))
            throw new ReportLayoutException("矩阵行列标题只支持绑定数据字段的图片。");
        cell.Components = prototype.Components.Select(item => factory.Create(item, 0, options)).ToArray();
    }
}
