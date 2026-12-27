using ArtsReport.Core;

namespace ArtsReport.Designer.Abstractions;

public sealed partial class ReportTemplateValidator
{
    /// <summary>遍历所有已配置角色（包括暂未启用的小计），让潜在外观错误在预览之前可定位。</summary>
    private static void ValidateMatrixAppearance(MatrixObject matrix, string path, List<ReportValidationIssue> issues)
    {
        if (matrix.Appearance is not MatrixAppearanceTemplate appearance) return;
        var rows = appearance.Headers.Select((row, index) => (Row: row, Role: $"表头[{index}]"))
            .Concat(appearance.Subtotals.Select((row, index) => (Row: row, Role: $"行小计[{index}]")))
            .Append((Row: appearance.Detail, Role: "明细"));
        if (appearance.Total is not null) rows = rows.Append((Row: appearance.Total, Role: "底部总计"));
        foreach (var item in rows)
        {
            string rowPath = $"{path}/外观/{item.Role}";
            if (!double.IsFinite(item.Row.Height) || item.Row.Height < 0)
                Add(issues, ReportValidationSeverity.Error, "MATRIX_ROW_HEIGHT_INVALID", "Matrix 手工行高必须是非负有限毫米数值，零保持默认高度。", rowPath, matrix.Id);
            var cells = item.Row.RowHeaders.Select((cell, index) => (Cell: cell, Role: $"行标题[{index}]"))
                .Concat(item.Row.Subtotals.Select((cell, index) => (Cell: cell, Role: $"列小计[{index}]")))
                .Append((Cell: item.Row.Detail, Role: "明细列"));
            if (item.Row.Total is not null) cells = cells.Append((Cell: item.Row.Total, Role: "行总计"));
            foreach (var cell in cells)
            {
                string cellPath = $"{rowPath}/{cell.Role}";
                ValidateMatrixAppearanceCell(cell.Cell, cellPath, matrix.Id, issues);
                ValidateCellConditions(cell.Cell, cellPath, matrix.Id,
                    !item.Role.StartsWith("表头", StringComparison.Ordinal) && !cell.Role.StartsWith("行标题", StringComparison.Ordinal), issues);
            }
        }
    }

    /// <summary>静态检查条件样式及可用上下文，不执行表达式或访问数据；草稿条件保持可编辑。</summary>
    private static void ValidateCellConditions(TableCell cell, string path, string objectId, bool supportedContext, List<ReportValidationIssue> issues)
    {
        ValidateAdditionalFormats(cell.AdditionalFormats, path, objectId, issues);
        if (cell.BorderSides?.GetValidationError() is string borderError)
            Add(issues, ReportValidationSeverity.Error, "CELL_BORDER_SIDES_INVALID", borderError, path, objectId);
        if (cell.ValueFormat?.GetValidationError(cell.NumberFormat) is string valueError)
            Add(issues, ReportValidationSeverity.Error, "CELL_VALUE_FORMAT_INVALID", valueError, path, objectId);
        for (int index = 0; index < cell.ConditionalFormats.Count; index++)
        {
            ReportConditionalFormat format = cell.ConditionalFormats[index];
            string conditionPath = $"{path}/条件[{index}]";
            if (!supportedContext)
                Add(issues, ReportValidationSeverity.Error, "MATRIX_HIGHLIGHT_CONTEXT_UNSUPPORTED", "Matrix表头/行标题条件上下文尚未支持。", conditionPath, objectId);
            if (format.GetValidationError(false) is string error)
                Add(issues, ReportValidationSeverity.Error, "CELL_HIGHLIGHT_INVALID", error, conditionPath, objectId);
        }
    }

    /// <summary>只校验实际使用的样式字段；文字/表达式/跨度不参与角色样式，不能按普通表格语义误报。</summary>
    private static void ValidateMatrixAppearanceCell(TableCell cell, string path, string objectId, List<ReportValidationIssue> issues)
    {
        if (cell.NumberFormat?.GetValidationError() is string error)
            Add(issues, ReportValidationSeverity.Error, "MATRIX_NUMBER_FORMAT_INVALID", error, path, objectId);
        if (cell.FontSize is double size && (!double.IsFinite(size) || size <= 0))
            Add(issues, ReportValidationSeverity.Error, "MATRIX_APPEARANCE_FONT_SIZE_INVALID", "Matrix 外观字号必须是正有限磅数，留空继承。", path, objectId);
        if (cell.BorderWidth is double width && (!double.IsFinite(width) || width < 0))
            Add(issues, ReportValidationSeverity.Error, "MATRIX_APPEARANCE_BORDER_WIDTH_INVALID", "Matrix 外观边框宽度必须是非负有限数值，留空继承。", path, objectId);
        if (!Enum.IsDefined(cell.HorizontalAlignment) || !Enum.IsDefined(cell.VerticalAlignment))
            Add(issues, ReportValidationSeverity.Error, "MATRIX_APPEARANCE_ALIGNMENT_INVALID", "Matrix 外观对齐方式无效。", path, objectId);
        if (cell.BorderLines is ReportBorderLines lines && (lines & ~ReportBorderLines.All) != 0)
            Add(issues, ReportValidationSeverity.Error, "MATRIX_APPEARANCE_BORDER_LINES_INVALID", "Matrix 外观边线包含未知标记。", path, objectId);
    }
}
