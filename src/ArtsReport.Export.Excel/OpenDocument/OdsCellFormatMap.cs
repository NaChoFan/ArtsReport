namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>已验证数值段的比较与单位投影引用，登记格样式时转换为固定数值类型条件。</summary>
/// <param name="Condition">唯一数字规划产生的value()有限比较，不接收任意公式。</param>
/// <param name="DataName">保留原条件上下文的公共数据样式名。</param>
internal sealed record OdsCellFormatMap(string Condition, string DataName);
