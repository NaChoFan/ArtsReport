using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>检查全部多指标物理格并逐指标提取标题、明细、列合计及底部汇总。只承认声明顺序相同的重复指标组。</summary>
    /// <param name="source">原生矩阵节点。</param>
    /// <param name="matrix">已读取指标表达式和排列方式的统一矩阵。</param>
    /// <param name="rows">预先检查过宽高数量的矩形网格。</param>
    /// <param name="options">携带原生单元格留白策略的导入参数。</param>
    /// <returns>所有被折叠的行列都可以由保留的角色完整恢复时返回真。</returns>
    private static bool ReadMetricAppearances(XElement source, MatrixObject matrix, XElement[][] rows, ReportLoadOptions options)
    {
        int count = matrix.RowMeasures.Count;
        bool side = matrix.MeasuresSideBySide;
        var attributes = MatrixStyleAttributes();
        var sourceRows = source.Elements("TableRow").ToArray();
        if (sourceRows.Any(row => row.Attribute("Height") is null || row.Elements().Any(item => item.Name != "TableCell") ||
            row.Attributes().Any(a => a.Name.LocalName is not ("Name" or "Height" or "MinHeight" or "MaxHeight" or "AutoSize")))) return false;
        if (source.Elements("TableColumn").Any(column => column.Attributes().Any(a => a.Name.LocalName is not
            ("Name" or "Width" or "MinWidth" or "MaxWidth" or "AutoSize")))) return false;
        for (int row = 0; row < rows.Length; row++)
        for (int column = 0; column < rows[row].Length; column++)
        {
            var cell = rows[row][column];
            if (cell.HasElements || !HasSupportedMatrixFill(cell, attributes) || !HasSupportedNativeFormat(cell)) return false;
            int rowSpan = column == 0 && (side ? row == 0 : row > 0 && (row - 1) % count == 0) ? (side ? 2 : count) : 1;
            int colSpan = side && row == 0 && column > 0 && (column - 1) % count == 0 ? count : 1;
            if (GetDouble(cell, "RowSpan", 1) != rowSpan || GetDouble(cell, "ColSpan", 1) != colSpan) return false;
            bool covered = side ? row == 0 && column > 0 && colSpan == 1 || row == 1 && column == 0
                : column == 0 && row > 0 && rowSpan == 1;
            if (covered && !string.IsNullOrWhiteSpace(GetString(cell, "Text"))) return false;
        }
        var styles = sourceRows.Select(row => MapTableRow(row, options.RestoreNativeCellPadding)).ToArray();
        for (int i = 0; i < rows.Length; i++)
        for (int j = 0; j < rows[i].Length; j++)
            if (ReadMatrixGlassFill(rows[i][j]) is { } fill) styles[i].Cells[j].Background = fill;
        for (int index = 0; index < count; index++)
        {
            int detailRow = side ? 2 : 1 + index;
            int totalRow = detailRow + (side ? 1 : count);
            int detail = side ? 1 + index : 2;
            int total = detail + (side ? count : 1);
            var measure = matrix.RowMeasures[index];
            if (side && matrix.ShowRowTotals && GetString(rows[1][total], "Text") != measure.Title ||
                !side && matrix.ShowColumnTotals && GetString(rows[totalRow][1], "Text") != measure.Title) return false;
            measure.Appearance = new()
            {
                Headers = [MetricRole(styles[side ? 1 : 0], side ? 0 : 1, detail, matrix.ShowRowTotals ? total : null)],
                Detail = MetricRole(styles[detailRow], side ? 0 : 1, detail, matrix.ShowRowTotals ? total : null),
                Total = matrix.ShowColumnTotals ? MetricRole(styles[totalRow], side ? 0 : 1, detail, matrix.ShowRowTotals ? total : null) : null,
            };
        }
        return true;
    }

    /// <summary>提取同一行内的一个指标。纵排存指标名列，横排存行标题列，保留独立的行高策略。</summary>
    /// <param name="row">已转换为毫米及统一颜色格式的原型行。</param>
    /// <param name="label">行标签位置。</param>
    /// <param name="detail">该指标的明细位置。</param>
    /// <param name="total">可选的行总计位置。</param>
    /// <returns>完整可编辑的单行角色。</returns>
    private static MatrixRowAppearance MetricRole(TableRow row, int label, int detail, int? total) => new()
    {
        Height = row.Height, MinHeight = row.MinHeight, MaxHeight = row.MaxHeight ?? 0, AutoSize = row.AutoSize,
        RowHeaders = [row.Cells[label]], Detail = row.Cells[detail], Total = total is int last ? row.Cells[last] : null,
    };
}
