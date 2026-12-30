using System.Globalization;
using System.Net;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Rendering.WebMarkup;

/// <summary>HTML表格的共享笔画适配器；冻结网格与原生文本分层，不用CSS近似点划线或双线。</summary>
internal static class HtmlTableBorderMarkup
{
    private const double Scale = 96d / 25.4;
    private static readonly ReportBorderLines[] Edges = [ReportBorderLines.Left, ReportBorderLines.Top, ReportBorderLines.Right, ReportBorderLines.Bottom];

    /// <summary>按有效逐边覆盖判断是否需要矢量路径；四边Solid覆盖统一Dash时保留旧实线HTML。</summary>
    /// <param name="table">已准备的格集合。</param><param name="component">表格基础外观。</param><returns>是否存在有效非Solid声明。</returns>
    internal static bool Required(TableLayoutContent table, LayoutComponent component) => table.Rows.SelectMany(row => row.Cells)
        .Any(cell => Edges.Any(edge => TableCellBorderResolver.ResolveForDiagnostics(component, cell, edge).Style != ReportBorderStyle.Solid));

    /// <summary>按冻结宽高和合并占位计算共享笔画；占位使用区间，避免大跨度展开成整张二维位图。</summary>
    /// <param name="table">冻结表格。</param><param name="component">包含模型坐标和基础线宽的组件。</param>
    /// <returns>不持有原模型的笔画列表。</returns><exception cref="ReportLayoutException">格网、数值或共享样式几何无效。</exception>
    internal static IReadOnlyList<TableBorderStroke> Create(TableLayoutContent table, LayoutComponent component)
    {
        if (!double.IsFinite(component.Bounds.Width) || component.Bounds.Width < 0 ||
            !double.IsFinite(component.Bounds.Height) || component.Bounds.Height < 0)
        {
            throw new ReportLayoutException("HTML表格组件的宽度和高度必须有限且非负。");
        }

        double[] columns = Prefix(table.ResolveColumnWidths(component.Bounds.Width), component.Bounds.Left);
        double[] rows = Prefix(table.Rows.Select(row => row.Height), component.Bounds.Top);
        List<TableBorderStroke> result = [];
        List<(int EndRow, int FirstColumn, int EndColumn)> active = [];
        for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            active.RemoveAll(span => span.EndRow <= rowIndex); int columnIndex = 0;
            foreach (TableLayoutCell cell in table.Rows[rowIndex].Cells)
            {
                // 跳过上方RowSpan占位；本行的ColumnSpan由游标推进，不制造占位单元格。
                while (true)
                {
                    int end = active.Where(span => span.FirstColumn <= columnIndex && columnIndex < span.EndColumn).Select(span => span.EndColumn).DefaultIfEmpty(columnIndex).Max();
                    if (end == columnIndex) break; columnIndex = end;
                }
                int columnSpan = Math.Max(1, cell.ColumnSpan), rowSpan = Math.Max(1, cell.RowSpan);
                if (columnIndex >= columns.Length - 1 || columnSpan > columns.Length - 1 - columnIndex || rowSpan > table.Rows.Count - rowIndex
                    || active.Any(span => span.FirstColumn < columnIndex + columnSpan && columnIndex < span.EndColumn))
                    throw new ReportLayoutException("HTML表格合并跨度越界或覆盖已有合并格。");
                LayoutRectangle bounds = new(columns[columnIndex], rows[rowIndex], columns[columnIndex + columnSpan] - columns[columnIndex], rows[rowIndex + rowSpan] - rows[rowIndex]);
                result.AddRange(TableBorderGeometry.Create(bounds, component, cell, Scale));
                if (rowSpan > 1) active.Add((rowIndex + rowSpan, columnIndex, columnIndex + columnSpan));
                columnIndex += columnSpan;
            }
        }
        return result;
    }

    /// <summary>新路径采用冻结行高总和，文本脱离表格内在尺寸计算，不能把物理格网撑大。</summary>
    /// <param name="table">冻结表格。</param><returns>有限非负毫米总高。</returns>
    internal static double Height(TableLayoutContent table) => Prefix(table.Rows.Select(row => row.Height), 0)[^1];

    /// <summary>输出绝对SVG线层；viewBox保留组件原点，图案相位来自共享几何，外侧双线不被SVG自身裁掉。</summary>
    /// <param name="builder">当前HTML缓冲区。</param><param name="component">组件坐标及宽度。</param>
    /// <param name="height">冻结毫米总高。</param><param name="strokes">已验证的共享笔画。</param>
    internal static void Append(StringBuilder builder, LayoutComponent component, double height, IReadOnlyList<TableBorderStroke> strokes)
        => AppendLayer(builder, component.Bounds with { Height = height }, strokes, "table-border-layer");

    /// <summary>在报表带内独立绘制实际需要的边，不改变内层组件的相对定位原点。</summary>
    /// <param name="builder">当前 HTML 缓冲区。</param>
    /// <param name="band">已定位并求出实际高度的报表带。</param>
    internal static void AppendBandBorder(StringBuilder builder, LayoutBand band)
    {
        if (band.BorderLines != ReportBorderLines.None)
            AppendLayer(builder, band.Bounds, TableBorderGeometry.CreateForBand(band, Scale), "band-border-layer");
    }

    /// <summary>输出与矩形等大的矢量层，共享几何保留每条边的颜色、宽度和点划线相位。</summary>
    /// <param name="builder">当前 HTML 缓冲区。</param>
    /// <param name="bounds">纸面矩形，单位为毫米。</param>
    /// <param name="strokes">按像素转换的笔画。</param>
    /// <param name="layer">渲染器固定的图层类名。</param>
    private static void AppendLayer(StringBuilder builder, LayoutRectangle bounds, IReadOnlyList<TableBorderStroke> strokes, string layer)
    {
        builder.Append($"<svg class=\"{layer}\" xmlns=\"http://www.w3.org/2000/svg\" aria-hidden=\"true\" focusable=\"false\" width=\"{N(bounds.Width * Scale)}\" height=\"{N(bounds.Height * Scale)}\" viewBox=\"{N(bounds.Left * Scale)} {N(bounds.Top * Scale)} {N(bounds.Width * Scale)} {N(bounds.Height * Scale)}\" style=\"position:absolute;left:0;top:0;overflow:visible;pointer-events:none;\">");
        foreach (TableBorderStroke stroke in strokes)
        {
            builder.Append($"<line x1=\"{N(stroke.X1)}\" y1=\"{N(stroke.Y1)}\" x2=\"{N(stroke.X2)}\" y2=\"{N(stroke.Y2)}\" stroke=\"{WebUtility.HtmlEncode(ReportWebColor.ToCss(stroke.Color))}\" stroke-width=\"{N(stroke.Width)}\" stroke-linecap=\"{(stroke.SquareCaps ? "square" : "butt")}\"");
            if (stroke.DashPattern.Count > 0) builder.Append($" stroke-dasharray=\"{string.Join(' ', stroke.DashPattern.Select(N))}\" stroke-dashoffset=\"{N(stroke.DashOffset)}\"");
            builder.Append("/>");
        }
        builder.AppendLine("</svg>");
    }

    /// <summary>实线和矢量边框共用已冻结的视觉行，避免浏览器按更宽的网页字体再次改变分页结果。</summary>
    internal static string GetDisplayText(TableLayoutCell cell) =>
        cell.MeasuredLines is { } lines ? string.Join("\n", lines) : cell.Text;

    /// <summary>保留冻结格内的原生HTML文字、换行和对齐；独立有界盒不参与行列内在尺寸计算。</summary>
    /// <param name="builder">当前HTML缓冲区。</param><param name="cell">只读内容及内边距声明。</param>
    /// <param name="matrix">矩阵使用原生紧凑的默认水平留白，显式留白始终优先。</param>
    internal static void AppendText(StringBuilder builder, TableLayoutCell cell, bool matrix)
    {
        string alignment = cell.VerticalAlignment switch { TextVerticalAlignment.Center => "center", TextVerticalAlignment.Bottom => "flex-end", _ => "flex-start" };
        builder.Append($"<div class=\"table-cell-content\" style=\"position:absolute;inset:0;overflow:hidden;box-sizing:border-box;display:flex;flex-direction:column;justify-content:{alignment};");
        if (cell.Padding is { } original)
        {
            ReportPadding padding = ReportPaddingGeometry.Copy(original)!;
            builder.Append($"padding:{N(padding.Top)}mm {N(padding.Right)}mm {N(padding.Bottom)}mm {N(padding.Left)}mm;");
        }
        else builder.Append(matrix ? "padding:0 2px;" : "padding:2px 4px;");
        builder.Append("\"><div>"); builder.Append(WebUtility.HtmlEncode(GetDisplayText(cell))); builder.Append("</div></div>");
    }

    /// <summary>建立有限非负尺寸的坐标前缀；在生成任何笔画之前拒绝溢出或非法尺寸。</summary>
    /// <param name="sizes">毫米尺寸。</param><param name="origin">可为负的有限坐标原点。</param><returns>含起点与全部终点的坐标序列。</returns>
    private static double[] Prefix(IEnumerable<double> sizes, double origin)
    {
        if (!double.IsFinite(origin)) throw new ReportLayoutException("HTML表格原点必须有限。");
        List<double> positions = [origin];
        foreach (double size in sizes)
        {
            double next = positions[^1] + size;
            if (!double.IsFinite(size) || size < 0 || !double.IsFinite(next)) throw new ReportLayoutException("HTML表格尺寸必须有限且非负，坐标不能溢出。");
            positions.Add(next);
        }
        return positions.ToArray();
    }

    /// <summary>完整保留已验证共享几何的数值，使用不受系统区域影响的SVG/CSS数值形式。</summary>
    /// <param name="value">已验证数值。</param><returns>不带单位的往返数值。</returns>
    private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
