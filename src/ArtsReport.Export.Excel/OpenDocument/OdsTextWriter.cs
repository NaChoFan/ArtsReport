using System.Xml.Linq;
using static ArtsReport.Export.Excel.OpenDocument.OdsNamespaces;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>按ODF文字规则保留空格、制表、换行和Unicode，避免XML默认空白折叠。</summary>
internal static class OdsTextWriter
{
    /// <summary>创建单元格的原生段落；RTF使用已准备片段，不重复输出完整原文。</summary>
    /// <param name="value">显示文字和可空字符片段。</param>
    /// <param name="styles">字符样式目录。</param>
    /// <returns>一个text:p元素。</returns>
    internal static XElement Paragraph(OdsCellValue value, OdsStyleCatalog styles)
    {
        XElement paragraph = new(Text + "p");
        if (value.Runs is null) Append(paragraph, value.Text);
        else foreach (var run in value.Runs)
        {
            XElement span = new(Text + "span", new XAttribute(Text + "style-name", styles.Run(run)));
            Append(span, run.Text); paragraph.Add(span);
        }
        return paragraph;
    }

    /// <summary>把业务文字写成ODF允许的安全文字节点，不将等号、尖括号或任何片段解释为公式或XML。</summary>
    /// <param name="parent">段落或字符片段。</param>
    /// <param name="text">原始显示文字。</param>
    private static void Append(XElement parent, string text)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        int start = 0;
        for (int index = 0; index < normalized.Length; index++)
        {
            char value = normalized[index]; if (value is not (' ' or '\t' or '\n')) continue;
            if (index > start) parent.Add(new XText(normalized[start..index]));
            if (value == ' ')
            {
                int count = 1; while (index + 1 < normalized.Length && normalized[index + 1] == ' ') { count++; index++; }
                parent.Add(new XElement(Text + "s", new XAttribute(Text + "c", count)));
            }
            else parent.Add(new XElement(Text + (value == '\t' ? "tab" : "line-break")));
            start = index + 1;
        }
        if (start < normalized.Length) parent.Add(new XText(normalized[start..]));
    }
}
