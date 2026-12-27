namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>表示已经求值并登记样式的单个ODS内容锚点，覆盖格不复制此值。</summary>
/// <param name="Range">内容及合并占用的原生网格范围。</param>
/// <param name="Value">与显示文本分离的类型原值。</param>
/// <param name="StyleName">当前工作簿内的原生单元格样式名。</param>
internal sealed record OdsCell(OdsCellRange Range, OdsCellValue Value, string StyleName);
