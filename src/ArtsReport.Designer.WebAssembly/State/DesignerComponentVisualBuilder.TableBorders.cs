using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering.WebMarkup;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerComponentVisualBuilder
{
    /// <summary>只投影设计列宽、行高、跨度和边线，复用网页版的矢量边框。未完成或非法的表格保留编辑入口并显示诊断。</summary>
    /// <param name="table">模板中的普通表格，不读取组件绑定、表达式或脚本。</param>
    /// <param name="styles">当前报表的命名样式，用于解析首层边框继承。</param>
    /// <returns>安全编码的 SVG 和诊断。生成失败时只返回诊断，不能伪造实线。</returns>
    internal static (string? Svg, string? Error) BuildTableBorders(TableObject table, IEnumerable<ReportStyle> styles)
    {
        var named = DesignerState.FindComponentStyle(table, styles);
        bool inherit = named?.ApplyBorder == true && table.BorderLines == ReportBorderLines.None;
        LayoutComponent component = new()
        {
            Bounds = new(table.Left, table.Top, table.Width, table.Height),
            BorderColor = NormalizeColor(inherit ? named!.BorderColor : table.BorderColor, "#000000"),
            BorderWidth = inherit ? named!.BorderWidth : table.BorderWidth,
        };
        TableLayoutContent layout = new()
        {
            ColumnWidths = DesignerState.GetTableColumnWidths(table).ToList(),
            Rows = table.Rows.Select(row => new TableLayoutRow
            {
                Height = Math.Max(1, row.Height),
                Cells = row.Cells.Select(BorderLayout).ToList(),
            }).ToList(),
        };
        try
        {
            // 单边覆盖由共享几何严格校验六位色值。统一颜色沿用设计器的安全颜色集，禁止外部资源进入内联 SVG。
            foreach (var cell in layout.Rows.SelectMany(row => row.Cells))
                if (cell.BorderColor is not null) cell.BorderColor = NormalizeColor(cell.BorderColor, component.BorderColor);
            var strokes = HtmlTableBorderMarkup.Create(layout, component);
            StringBuilder builder = new();
            HtmlTableBorderMarkup.Append(builder, component, HtmlTableBorderMarkup.Height(layout), strokes);
            return (builder.ToString(), null);
        }
        catch (ReportLayoutException error)
        {
            return (null, error.Message);
        }
    }
}
