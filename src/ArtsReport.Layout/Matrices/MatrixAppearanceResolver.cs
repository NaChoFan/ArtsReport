using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>把角色模板的静态外观复制到动态单元格，不替换文本、数值或生成的合并跨度。</summary>
internal static class MatrixAppearanceResolver
{
    /// <summary>只应用外观覆盖，保留原格式码优先级及明确false粗斜体。</summary>
    public static void Apply(TableLayoutCell cell, TableCell? style)
    {
        if (style is null) return;
        cell.MatrixTemplate = style;
        cell.WordWrap = style.WordWrap;
        cell.Padding = ReportPaddingGeometry.Copy(style.Padding);
        cell.FontFamily = style.FontFamily ?? cell.FontFamily;
        cell.FontSize = style.FontSize ?? cell.FontSize;
        cell.Bold = style.Bold ?? cell.Bold; cell.Italic = style.Italic ?? cell.Italic;
        cell.Foreground = style.Foreground ?? cell.Foreground; cell.Background = style.Background ?? cell.Background;
        cell.HorizontalAlignment = style.HorizontalAlignment; cell.VerticalAlignment = style.VerticalAlignment;
        cell.BorderLines = style.BorderLines ?? cell.BorderLines; cell.BorderColor = style.BorderColor ?? cell.BorderColor;
        cell.BorderWidth = style.BorderWidth ?? cell.BorderWidth;
        cell.BorderStyle = style.BorderStyle ?? cell.BorderStyle;
        cell.BorderSides = style.BorderSides?.Clone() ?? cell.BorderSides;
        cell.FormatString ??= style.FormatString;
    }

    /// <summary>标题格逐位置应用样式，行高只在明确配置正有限值时替代8毫米。</summary>
    public static TableLayoutRow CreateRow(List<TableLayoutCell> cells, MatrixRowAppearance? appearance, int headerCount)
    {
        double height = appearance?.Height ?? 0;
        if (!double.IsFinite(height) || height < 0) throw new ReportLayoutException("Matrix模板行高必须为非负有限毫米值。");
        for (int index = 0; index < Math.Min(headerCount, cells.Count); index++) Apply(cells[index], appearance?.RowHeaders.ElementAtOrDefault(index));
        return new() { Height = MatrixRowHeightResolver.Resolve(height > 0 ? height : 8, appearance), Cells = cells, MatrixAppearance = appearance };
    }

    /// <summary>表头按动态列角色选择模板，合并格只消费其锚点角色外观，不改跨度或文字。</summary>
    public static void ApplyHeader(TableLayoutRow row, MatrixRowAppearance? appearance, int headerCount, IReadOnlyList<int> levels)
    {
        int column = 0;
        foreach (TableLayoutCell cell in row.Cells)
        {
            TableCell? style = column < headerCount ? appearance?.RowHeaders.ElementAtOrDefault(column)
                : column - headerCount < levels.Count ? Column(appearance, levels[column - headerCount]) : appearance?.Total;
            Apply(cell, style);
            column += Math.Max(1, cell.ColumnSpan);
        }
    }

    /// <summary>重复明细与父级小计只按角色取外观，不按动态输出列序号索引源模板。</summary>
    public static TableCell? Column(MatrixRowAppearance? row, int level) => level < 0 ? row?.Detail : row?.Subtotals.ElementAtOrDefault(level);
}
