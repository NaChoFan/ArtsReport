using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using static ArtsReport.Export.Word.Import.DocxPackageReader;
using static ArtsReport.Export.Word.Import.DocxReportImporter;

namespace ArtsReport.Export.Word.Import;

/// <summary>单次导入共享的静态内容转换器，维护独立名称、资源限制和去重诊断。</summary>
internal sealed class DocxContentMapper(CancellationToken token)
{
    private int _count;
    private int _characters;
    private int _positions;

    /// <summary>按转换种类收集提示，避免每行重复报告相同损失。</summary>
    internal HashSet<string> Diagnostics { get; } = new(StringComparer.Ordinal)
    {
        "导入保留正文顺序和显式分页，字体、间距、自动换页和表格外观由报表布局重新计算。",
    };

    /// <summary>添加一个独立的静态报表带，保持段落和表格在文件中的原始先后顺序。</summary>
    /// <param name="page">当前逻辑页面。</param>
    /// <param name="component">转换后的独立组件。</param>
    internal void Add(ReportPage page, ReportComponent component)
    {
        token.ThrowIfCancellationRequested();
        if (++_count > 10000) throw new InvalidDataException("DOCX 正文组件数量超过 1 万。");
        component.Name = (component is TableObject ? "Table" : "Text") + _count.ToString(CultureInfo.InvariantCulture);
        page.Bands.Add(new ReportBand
        {
            Kind = ReportBandKind.ReportTitle, Name = $"Block{_count}", Height = component.Height,
            CanBreak = true, Components = [component],
        });
    }

    /// <summary>保留普通段落及 Word 文本框内的独立正文，避免重复导入兼容回退副本。</summary>
    /// <param name="block">主文档的段落。</param>
    /// <returns>可逐个导入的段落。</returns>
    internal IEnumerable<XElement> Paragraphs(XElement block)
    {
        var boxes = block.Descendants(W + "txbxContent").Where(box => !box.Ancestors().Any(a => a.Name.LocalName == "Fallback")).ToArray();
        if (boxes.Length == 0 || TextNodes(block).Any()) yield return block;
        if (boxes.Length == 0) yield break;
        Diagnostics.Add("文本框已转换为普通段落，未保留浮动锚点与层级。");
        foreach (var box in boxes)
            foreach (var paragraph in box.Elements(W + "p")) yield return paragraph;
    }

    /// <summary>收集只属于本段的可见字符节点，不展开域、删除记录或嵌套文本框。</summary>
    /// <param name="paragraph">当前段落。</param>
    /// <returns>可见字符、换行、制表及分页标记。</returns>
    private static IEnumerable<XElement> TextNodes(XElement paragraph) => paragraph.Descendants().Where(n =>
        n.Name.Namespace == W && n.Name.LocalName is "t" or "br" or "cr" or "tab" or "noBreakHyphen"
        && n.Ancestors(W + "p").FirstOrDefault() == paragraph
        && !n.Ancestors().Any(a => a.Name == W + "del" || a.Name == W + "moveFrom" || a.Name.LocalName == "Fallback"));

    /// <summary>提取文字和显式换行，使用内部换页标记保留段落内分页。</summary>
    /// <param name="paragraph">当前段落。</param>
    /// <returns>已脱离 XML 的普通字符串。</returns>
    internal string ReadText(XElement paragraph)
    {
        token.ThrowIfCancellationRequested();
        if (paragraph.Descendants().Any(n => n.Name.LocalName is "drawing" or "pict" or "hyperlink" or "sym" or "footnoteReference" or "endnoteReference"))
            Diagnostics.Add("未保留绘图、图片、符号、链接动作和脚注，已提取可用正文。");
        if (paragraph.Descendants().Any(n => n.Name.LocalName is "numPr" or "pStyle" or "rStyle" or "u" or "strike" or "ins" or "del"))
            Diagnostics.Add("未恢复命名样式、编号、装饰线及修订记录，只保留基础直接格式。");
        StringBuilder result = new();
        foreach (var node in TextNodes(paragraph))
        {
            result.Append(node.Name.LocalName switch
            {
                "t" => node.Value, "tab" => "\t", "noBreakHyphen" => "\u2011",
                "br" when (string?)node.Attribute(W + "type") == "page" => "\f", _ => "\n",
            });
            if (result.Length > 32768) throw new InvalidDataException("DOCX 单段文字超过 32768 个字符。");
        }
        if ((_characters += result.Length) > 2_000_000) throw new InvalidDataException("DOCX 正文超过 200 万个字符。");
        return result.ToString();
    }

    /// <summary>提取首个文字片段的字体、字号、颜色、粗斜体和段落对齐，始终关闭表达式。</summary>
    /// <param name="paragraph">源段落，可为空白单元格。</param>
    /// <param name="value">本段或本格显示文字。</param>
    /// <param name="width">显示宽度，毫米。</param>
    /// <returns>不会触发表达式求值的文字对象。</returns>
    internal TextObject Text(XElement? paragraph, string value, double width)
    {
        var props = paragraph?.Element(W + "pPr");
        var runs = paragraph?.Descendants(W + "r").Where(r => r.Element(W + "t") != null).ToArray() ?? [];
        var first = runs.FirstOrDefault()?.Element(W + "rPr");
        if (runs.Skip(1).Any(r => !XNode.DeepEquals(first, r.Element(W + "rPr"))))
            Diagnostics.Add("段落内存在多种字符样式，采用首个文字片段的格式。");
        var run = first ?? props?.Element(W + "rPr");
        var fonts = run?.Element(W + "rFonts");
        string? family = (string?)fonts?.Attribute(W + "eastAsia") ?? (string?)fonts?.Attribute(W + "ascii") ?? (string?)fonts?.Attribute(W + "hAnsi");
        if (family != null && (family.Length is 0 or > 128 || !family.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.')))
        {
            family = null;
            Diagnostics.Add("不受支持的字体名称已改用默认字体。");
        }
        double size = 11;
        if (run?.Element(W + "sz")?.Attribute(W + "val") is { } raw)
        {
            if (!int.TryParse(raw.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int half) || half is < 2 or > 800)
                throw new InvalidDataException("DOCX 字号无效。");
            size = half / 2d;
        }
        return new()
        {
            Text = value, AllowExpressions = false, FontFamily = family, FontSize = size,
            Foreground = Color(run?.Element(W + "color"), "val"),
            Background = Color(run?.Element(W + "shd") ?? props?.Element(W + "shd"), "fill"),
            Bold = Enabled(run?.Element(W + "b")), Italic = Enabled(run?.Element(W + "i")),
            HorizontalAlignment = (string?)props?.Element(W + "jc")?.Attribute(W + "val") switch
            {
                "center" => TextHorizontalAlignment.Center, "right" or "end" => TextHorizontalAlignment.Right, _ => TextHorizontalAlignment.Left,
            },
            Width = width, Height = Math.Max(4, size * 25.4 / 72 * 1.3) * (value.Count(c => c == '\n') + 1),
            CanGrow = true, CanBreak = true, WordWrap = true,
        };
    }

    /// <summary>从表格网格和行读取列宽、真实单元格、表头及横纵合并。</summary>
    /// <param name="source">顶层 Word 表格。</param>
    /// <param name="available">可用正文宽度，毫米。</param>
    /// <returns>报表原生表格。</returns>
    internal TableObject Table(XElement source, double available)
    {
        Diagnostics.Add("表格保留内容和规则跨格，边线与定位按报表表格重建。");
        if (source.Descendants(W + "tbl").Any()) Diagnostics.Add("嵌套表格已合并为单元格中的多段文字。");
        var widths = source.Element(W + "tblGrid")?.Elements(W + "gridCol").Select(x => Millimeters(x, "w", 0)).ToArray() ?? [];
        if (widths.Length > 256) throw new InvalidDataException("DOCX 表格超过 256 列。");
        var table = new TableObject { CanBreak = true, VerticalPagination = true };
        Dictionary<int, TableCell> active = [];
        int columns = widths.Length, headers = 0;
        foreach (var tr in source.Elements(W + "tr"))
        {
            token.ThrowIfCancellationRequested();
            var trp = tr.Element(W + "trPr");
            if (headers == table.Rows.Count && Enabled(trp?.Element(W + "tblHeader"))) headers++;
            var rowHeight = trp?.Element(W + "trHeight");
            var row = new TableRow
            {
                Height = Math.Max(1, Millimeters(rowHeight, "val", 7)),
                AutoSize = (string?)rowHeight?.Attribute(W + "hRule") != "exact",
            };
            int column = 0;
            Dictionary<int, TableCell> next = [];
            foreach (var tc in tr.Elements(W + "tc"))
            {
                var props = tc.Element(W + "tcPr");
                if (!int.TryParse((string?)props?.Element(W + "gridSpan")?.Attribute(W + "val") ?? "1", NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int span) || span < 1 || span > 256 - column || (_positions += span) > 50_000)
                    throw new InvalidDataException("DOCX 表格跨列无效或全稿逻辑单元格超过 5 万。");
                var merge = props?.Element(W + "vMerge");
                if (merge != null && (string?)merge.Attribute(W + "val") != "restart")
                {
                    if ((string?)merge.Attribute(W + "val") is not (null or "continue") || !active.TryGetValue(column, out var previous)
                        || previous.ColumnSpan != span)
                        throw new InvalidDataException("DOCX 表格纵向合并缺少相匹配的起始格。");
                    if (tc.Descendants(W + "t").Any(t => !string.IsNullOrEmpty(t.Value)))
                        Diagnostics.Add("纵向合并延续格含额外文字，保留起始格内容。");
                    previous.RowSpan++;
                    next[column] = previous;
                }
                else
                {
                    var cell = Cell(tc, props);
                    cell.ColumnSpan = span;
                    if (merge != null) next[column] = cell;
                    row.Cells.Add(cell);
                }
                column += span;
            }
            if (column == 0) throw new InvalidDataException("DOCX 表格行没有可用单元格。");
            columns = Math.Max(columns, column);
            active = next;
            table.Rows.Add(row);
        }
        if (columns == 0 || table.Rows.Count == 0) throw new InvalidDataException("DOCX 表格没有可用行列。");
        bool useGrid = widths.Length == columns && widths.All(w => w > 0);
        double total = useGrid ? widths.Sum() : available;
        table.Width = Math.Min(total, available);
        for (int i = 0; i < columns; i++)
            table.Columns.Add(new TableColumn { Width = useGrid ? widths[i] / total * table.Width : table.Width / columns });
        table.Height = table.Rows.Sum(r => r.Height);
        table.HeaderRowCount = headers;
        table.RepeatHeader = headers > 0 && headers < table.Rows.Count;
        return table;
    }

    /// <summary>合并单个 Word 单元格内部的段落，禁止将外部文件的字符串当作报表表达式。</summary>
    /// <param name="tc">单元格节点。</param>
    /// <param name="props">单元格属性。</param>
    /// <returns>报表表格中的可编辑单元格。</returns>
    private TableCell Cell(XElement tc, XElement? props)
    {
        var paragraphs = tc.Descendants(W + "p").ToList();
        string value = string.Join("\n", paragraphs.Select(ReadText));
        if (value.Contains('\f')) Diagnostics.Add("单元格内的手动分页已转换为换行。");
        var style = Text(paragraphs.FirstOrDefault(), value.Replace('\f', '\n'), 1);
        return new()
        {
            Text = style.Text, AllowExpressions = false, FontSize = style.FontSize, FontFamily = style.FontFamily,
            Bold = style.Bold, Italic = style.Italic, Foreground = style.Foreground,
            Background = Color(props?.Element(W + "shd"), "fill") ?? style.Background,
            HorizontalAlignment = style.HorizontalAlignment,
            VerticalAlignment = (string?)props?.Element(W + "vAlign")?.Attribute(W + "val") switch
            {
                "center" => TextVerticalAlignment.Center, "bottom" => TextVerticalAlignment.Bottom, _ => TextVerticalAlignment.Top,
            },
        };
    }

    /// <summary>识别带有可选开关值的 Word 布尔节点。</summary>
    /// <param name="option">目标节点。</param>
    /// <returns>节点存在且未显式关闭时为真。</returns>
    internal static bool Enabled(XElement? option) => option != null && (string?)option.Attribute(W + "val") is not ("false" or "0" or "off");

    /// <summary>读取固定的六位 RGB 色，忽略自动色、主题色和非颜色字符串。</summary>
    /// <param name="node">颜色属性节点。</param>
    /// <param name="key">属性本地名。</param>
    /// <returns>带井号的颜色或空值。</returns>
    private static string? Color(XElement? node, string key)
        => (string?)node?.Attribute(W + key) is { Length: 6 } hex && hex.All(Uri.IsHexDigit) ? "#" + hex.ToUpperInvariant() : null;
}
