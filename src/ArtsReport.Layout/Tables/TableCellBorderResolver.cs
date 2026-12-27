using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>已解析的独立单边快照；值语义可安全用于Office样式目录去重。</summary>
public readonly record struct ResolvedTableCellBorder
{
    /// <summary>获取此边是否显示。</summary>
    public bool Visible { get; init; }
    /// <summary>获取最终颜色。</summary>
    public string Color { get; init; }
    /// <summary>获取最终正有限像素线宽；物理单位由输出端转换。</summary>
    public double Width { get; init; }
    /// <summary>获取逐边覆盖后的具名样式，未声明时使用Solid。</summary>
    public ReportBorderStyle Style { get; init; }
}

/// <summary>所有输出端共用单元格边线选择与单边/统一/组件继承顺序。</summary>
public static class TableCellBorderResolver
{
    /// <summary>解析单一边；逐边覆盖不能开启被关闭的边，非法新参数明确诊断。</summary>
    /// <param name="component">表格最终基础样式。</param>
    /// <param name="cell">单元格快照。</param>
    /// <param name="line">单一边线。</param>
    /// <returns>独立值快照。</returns>
    public static ResolvedTableCellBorder Resolve(LayoutComponent component, TableLayoutCell cell, ReportBorderLines line)
        => ResolveCore(component, cell, line, diagnosticOnly: false);

    /// <summary>仅供设计期诊断读取未实现样式；调用方必须显示诊断，不能将返回值用于实线绘制。</summary>
    /// <param name="component">表格基础样式。</param>
    /// <param name="cell">单元格快照。</param>
    /// <param name="line">单一边线。</param>
    /// <returns>包含原样式的快照，不表示具备绘制能力。</returns>
    public static ResolvedTableCellBorder ResolveForDiagnostics(LayoutComponent component, TableLayoutCell cell, ReportBorderLines line)
        => ResolveCore(component, cell, line, diagnosticOnly: true);

    /// <summary>仅允许共享几何读取完整样式；能力判断由几何负责，不能供旧绘制端绕过检查。</summary>
    internal static ResolvedTableCellBorder ResolveForGeometry(LayoutComponent component, TableLayoutCell cell, ReportBorderLines line)
        => ResolveCore(component, cell, line, diagnosticOnly: true);

    private static ResolvedTableCellBorder ResolveCore(LayoutComponent component, TableLayoutCell cell, ReportBorderLines line, bool diagnosticOnly)
    {
        ArgumentNullException.ThrowIfNull(component); ArgumentNullException.ThrowIfNull(cell);
        if (line is not (ReportBorderLines.Left or ReportBorderLines.Top or ReportBorderLines.Right or ReportBorderLines.Bottom)) throw new ArgumentOutOfRangeException(nameof(line), "必须指定单一边线。");
        if (cell.BorderSides?.GetValidationError() is string error) throw new ReportLayoutException(error);
        var side = cell.BorderSides?.GetSide(line);
        ReportBorderStyle style = side?.Style ?? cell.BorderStyle ?? ReportBorderStyle.Solid;
        if (!Enum.IsDefined(style)) throw new ReportLayoutException("单元格边线样式必须为已定义的具名样式。");
        if (!diagnosticOnly && style != ReportBorderStyle.Solid)
            throw new ReportLayoutException($"TABLE_BORDER_STYLE_UNSUPPORTED：单元格边线样式{style}尚未贯通绘制端，不能降级成实线输出。");
        return new()
        {
            Visible = (cell.BorderLines ?? ReportBorderLines.All).HasFlag(line),
            Color = side?.Color ?? (string.IsNullOrWhiteSpace(cell.BorderColor) ? component.BorderColor : cell.BorderColor),
            Width = ReportBorderWidthConverter.NormalizePixels(side?.Width ?? cell.BorderWidth ?? component.BorderWidth),
            Style = style,
        };
    }
}
