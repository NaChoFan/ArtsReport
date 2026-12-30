using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>为绘制端统一合并表格组件与单元格样式，保留可空覆盖和显式false语义。</summary>
public static class TableCellStyleResolver
{
    /// <summary>创建独立文字样式快照，不修改组件或单元格；背景仅携带单元格覆盖，组件底色由外层先绘制。</summary>
    /// <param name="component">表格组件基础样式。</param>
    /// <param name="cell">单元格样式与对齐覆盖。</param>
    /// <returns>供文字、底色覆盖与边框绘制消费的新样式对象。</returns>
    public static LayoutComponent Resolve(LayoutComponent component, TableLayoutCell cell)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(cell);
        return new()
        {
            Content = new TextLayoutContent
            {
                Text = cell.Text, MeasuredLines = cell.MeasuredLines,
                FixedLineHeight = cell.MeasuredLines is null ? 0 : cell.MeasuredLineHeight,
                WordWrap = cell.WordWrap, UseFontMetricsLineHeight = true,
                Padding = ReportPaddingGeometry.Copy(cell.Padding),
                HorizontalAlignment = cell.HorizontalAlignment, VerticalAlignment = cell.VerticalAlignment,
            },
            FontFamily = cell.FontFamily ?? component.FontFamily,
            FontSize = cell.FontSize ?? component.FontSize,
            Foreground = cell.Foreground ?? component.Foreground,
            Background = cell.Background,
            Bold = cell.Bold ?? component.Bold,
            Italic = cell.Italic ?? component.Italic,
            FormatString = cell.FormatString,
            BorderLines = cell.BorderLines ?? ReportBorderLines.All,
            BorderColor = string.IsNullOrWhiteSpace(cell.BorderColor) ? component.BorderColor : cell.BorderColor,
            BorderWidth = cell.BorderWidth ?? component.BorderWidth,
        };
    }
}
