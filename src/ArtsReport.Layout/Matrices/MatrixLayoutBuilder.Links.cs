using System.Text;
using System.Text.Json;
using ArtsReport.Core;

namespace ArtsReport.Layout;

internal static partial class MatrixLayoutBuilder
{
    /// <summary>在排序及汇总已确定的单层交叉表中冻结明细参数。总计不产生钻取，整表可在多个页面间复制同一值。</summary>
    /// <param name="table">尚未插入额外标题的逻辑表。</param>
    /// <param name="matrix">定义行、列及正文链接的矩阵。</param>
    /// <param name="rows">已排序的原始行分组。</param>
    /// <param name="columns">已排序的原始列分组。</param>
    /// <param name="token">大矩阵准备期间使用的取消令牌。</param>
    private static void ApplyDetailLinks(TableLayoutContent table, MatrixObject matrix, IReadOnlyList<DimensionKey> rows,
        IReadOnlyList<DimensionKey> columns, CancellationToken token)
    {
        if (matrix.RowHeaderLink is null && matrix.ColumnHeaderLink is null && matrix.DetailCellLink is null) return;
        if (table.HeaderColumnCount != 1 || table.HeaderRowCount != 1 || matrix.RowMeasures.Count != 0)
            throw new ReportLayoutException("矩阵明细跳转要求行列均为单层且使用单指标。");
        if (matrix.ColumnHeaderLink is not null)
            for (int col = 0; col < columns.Count; col++)
                SetMatrixLink(table.Rows[0].Cells[col + 1], matrix, "column", columns[col].Values[0]);
        for (int row = 0; row < rows.Count; row++)
        {
            token.ThrowIfCancellationRequested();
            var cells = table.Rows[row + 1].Cells;
            if (matrix.RowHeaderLink is not null) SetMatrixLink(cells[0], matrix, "row", rows[row].Values[0]);
            if (matrix.DetailCellLink is null) continue;
            for (int col = 0; col < columns.Count; col++)
                SetMatrixLink(cells[col + 1], matrix, "detail", columns[col].Values[0], rows[row].Values[0]);
        }
    }

    /// <summary>仅向受信任的预览命令分配器传递原始分组值，浏览器页面不包含此载荷或目标路径。</summary>
    /// <param name="cell">接收动作的已确定单元格。</param>
    /// <param name="matrix">提供对象身份和悬停颜色的矩阵。</param>
    /// <param name="role">预先限定的标题或明细角色。</param>
    /// <param name="first">首个分组参数。</param>
    /// <param name="second">交叉格的第二个参数，标题链接为空。</param>
    private static void SetMatrixLink(TableLayoutCell cell, MatrixObject matrix, string role, string first, string? second = null)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
        {
            writer.WriteStartObject();
            writer.WriteString("matrixId", matrix.Id);
            writer.WriteString("role", role);
            writer.WriteStartArray("values");
            writer.WriteStringValue(first);
            if (second is not null) writer.WriteStringValue(second);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        cell.MatrixDetailPayload = Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
        cell.MatrixHoverBackground = matrix.HoverBackground;
    }
}
