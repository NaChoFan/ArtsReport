using System.Xml.Linq;
using ArtsReport.Core;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>从单层双轴的纵排行指标原型中逐一恢复标题、行高及交叉数值样式。其他布局仍使用原有诊断。</summary>
    /// <param name="grid">尚未收拢行指标的矩阵原型。</param>
    /// <param name="headerCount">固定标题行数。</param>
    /// <param name="measures">已通过公式及数值格式检查的各指标。</param>
    /// <param name="padding">导入策略是否恢复原生内边距。</param>
    /// <returns>角色、尺寸及全部单元格均经过验证时为真。</returns>
    private static bool ReadAdvancedMeasureStyles(XElement grid, int headerCount, List<MatrixMeasureDefinition> measures, bool padding)
    {
        var rows = grid.Elements("TableRow").ToArray();
        var columns = grid.Elements("TableColumn").ToArray();
        int count = measures.Count;
        if (headerCount != 1 || rows.Length != 1 + 2 * count || columns.Length != 4 || columns.Any(column => !IsMeasuredRole(column, "Width"))
            || rows.Any(row => !IsMeasuredRole(row, "Height") || row.Attributes().Any(a => a.Name.LocalName is not ("Name" or "Height"
                or "MinHeight" or "MaxHeight" or "AutoSize")))) return false;
        var attributes = MatrixStyleAttributes();
        for (int index = 0; index < rows.Length; index++)
        {
            int column = 0;
            foreach (var cell in rows[index].Elements("TableCell"))
            {
                if (cell.HasElements || !HasSupportedMatrixFill(cell, attributes) || !HasSupportedNativeFormat(cell)
                    || GetDouble(cell, "ColSpan", 1) != 1 && !(index == 0 && column == 0 && GetDouble(cell, "ColSpan", 1) == 2)
                    || GetDouble(cell, "RowSpan", 1) != 1 && !(index > 0 && (index - 1) % count == 0 && column == 0
                        && GetDouble(cell, "RowSpan", 1) == count)) return false;
                column++;
            }
        }
        for (int index = 0; index < measures.Count; index++)
            measures[index].Appearance = new MatrixAppearanceTemplate
            {
                Headers = [MeasureRow(rows[0], padding)],
                Detail = MeasureRow(rows[1 + index], padding),
                Total = MeasureRow(rows[1 + count + index], padding),
            };
        return true;
    }

    /// <summary>将四格角色原型映射为分组标题、指标名、明细数值和行总计。</summary>
    /// <param name="row">已经校验的单行原型。</param>
    /// <param name="padding">是否使用原生边距。</param>
    /// <returns>独立指标使用的样式与行高。</returns>
    private static MatrixRowAppearance MeasureRow(XElement row, bool padding)
    {
        var cells = MapTableRow(row, padding).Cells;
        return new()
        {
            Height = FromFastReportUnits(GetDouble(row, "Height", 18.9)),
            AutoSize = GetBool(row, "AutoSize", false),
            MinHeight = FromFastReportUnits(GetDouble(row, "MinHeight", 0)),
            MaxHeight = FromFastReportUnits(GetDouble(row, "MaxHeight", 1000)),
            RowHeaders = [cells[0], cells[1]], Detail = cells[2], Total = cells[3],
        };
    }
}
