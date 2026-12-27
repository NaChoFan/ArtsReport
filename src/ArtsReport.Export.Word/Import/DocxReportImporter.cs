using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ArtsReport.Core;
using static ArtsReport.Export.Word.Import.DocxPackageReader;

namespace ArtsReport.Export.Word.Import;

/// <summary>将普通 DOCX 正文显式转换为可编辑报表，不向模板加载器注册格式，不执行 Word 域或报表表达式。</summary>
public sealed class DocxReportImporter
{
    /// <summary>读取有界 DOCX 包并建立静态报表。每次调用均创建独立模型，导入不需要安装 Office。</summary>
    /// <param name="content">完整 DOCX 文件，大小不超过 16 MiB。</param>
    /// <param name="cancellationToken">用于终止解包检查及内容转换的取消令牌。</param>
    /// <returns>可编辑模型与转换损失说明。</returns>
    /// <exception cref="InvalidDataException">文件损坏、超限、存在外部关系或活动内容，或文档结构不受支持。</exception>
    /// <exception cref="OperationCanceledException">调用方已取消本次导入。</exception>
    public DocxImportResult Import(ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        try
        {
            XElement body = ReadBody(content, cancellationToken);
            var mapper = new DocxContentMapper(cancellationToken);
            var report = new ReportDocument { Name = "Word 导入报表" };
            var blocks = new List<XElement>();
            foreach (var block in body.Elements())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (block.Name == W + "sectPr") continue;
                if (block.Name != W + "p" && block.Name != W + "tbl")
                {
                    mapper.Diagnostics.Add("已忽略正文中不受支持的块级对象。");
                    continue;
                }
                blocks.Add(block);
                // Word 的节属性位于该节最后一个段落，其纸张设置应应用到此前收集的整个节。
                if (block.Element(W + "pPr")?.Element(W + "sectPr") is not { } section) continue;
                AppendSection(report, blocks, section, mapper, cancellationToken);
                blocks.Clear();
            }
            AppendSection(report, blocks, body.Element(W + "sectPr"), mapper, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new(report, mapper.Diagnostics);
        }
        catch (Exception ex) when (ex is XmlException or EndOfStreamException or NotSupportedException)
        {
            throw new InvalidDataException("DOCX 包的 XML 或压缩数据不受支持或不完整。", ex);
        }
    }

    /// <summary>按文档顺序生成普通段落和表格。每个独立报表带只输出一次，分页由布局层按真实内容处理。</summary>
    /// <param name="document">导入目标。</param>
    /// <param name="blocks">当前节下的顶层对象。</param>
    /// <param name="section">物理纸张和边距定义。</param>
    /// <param name="mapper">当前导入的内容转换器。</param>
    /// <param name="token">取消令牌。</param>
    private static void AppendSection(ReportDocument document, List<XElement> blocks, XElement? section,
        DocxContentMapper mapper, CancellationToken token)
    {
        if (section?.Element(W + "type")?.Attribute(W + "val")?.Value is not (null or "nextPage"))
            mapper.Diagnostics.Add("连续分节、奇偶页和分栏分节按新页近似处理。");
        if (section?.Elements().Any(e => e.Name.LocalName is "headerReference" or "footerReference") == true)
            mapper.Diagnostics.Add("只导入主文档，页眉和页脚未导入。");
        var page = AddPage(document, section);
        double width = page.Settings.Width - page.Settings.LeftMargin - page.Settings.RightMargin;
        foreach (var block in blocks)
        {
            token.ThrowIfCancellationRequested();
            if (block.Name == W + "tbl")
            {
                mapper.Add(page, mapper.Table(block, width));
                continue;
            }
            if (page.Bands.Count > 0 && DocxContentMapper.Enabled(block.Element(W + "pPr")?.Element(W + "pageBreakBefore")))
                page = AddPage(document, section);
            foreach (var paragraph in mapper.Paragraphs(block))
            {
                string[] pieces = mapper.ReadText(paragraph).Split('\f');
                for (int i = 0; i < pieces.Length; i++)
                {
                    if (i > 0) page = AddPage(document, section);
                    if (pieces[i].Length == 0 && (pieces.Length > 1 || paragraph.Element(W + "pPr")?.Element(W + "sectPr") != null)) continue;
                    mapper.Add(page, mapper.Text(paragraph, pieces[i], width));
                }
            }
        }
    }

    /// <summary>使用节定义建立独立页面，拒绝没有可用正文空间的纸张或异常页数。</summary>
    /// <param name="document">目标报表。</param>
    /// <param name="section">当前节属性。</param>
    /// <returns>已添加的页面。</returns>
    private static ReportPage AddPage(ReportDocument document, XElement? section)
    {
        if (document.Pages.Count >= 2048) throw new InvalidDataException("DOCX 显式分页和分节总数超过 2048。");
        var size = section?.Element(W + "pgSz");
        var margin = section?.Element(W + "pgMar");
        bool landscape = (string?)size?.Attribute(W + "orient") == "landscape";
        PageSettings settings = new()
        {
            Width = Millimeters(size, "w", landscape ? 297 : 210),
            Height = Millimeters(size, "h", landscape ? 210 : 297),
            LeftMargin = Millimeters(margin, "left", 10), RightMargin = Millimeters(margin, "right", 10),
            TopMargin = Millimeters(margin, "top", 10), BottomMargin = Millimeters(margin, "bottom", 10),
        };
        if (settings.Width - settings.LeftMargin - settings.RightMargin < 5 || settings.Height - settings.TopMargin - settings.BottomMargin < 5)
            throw new InvalidDataException("DOCX 页面尺寸或页边距未留下有效正文区域。");
        settings.Orientation = settings.Width > settings.Height ? PageOrientation.Landscape : PageOrientation.Portrait;
        var page = new ReportPage { Name = $"Page{document.Pages.Count + 1}", Settings = settings };
        document.Pages.Add(page);
        return page;
    }

    /// <summary>以二十分之一磅为单位读取 Word 尺寸。未声明时采用调用方提供的毫米值。</summary>
    /// <param name="element">保存尺寸的 XML 元素。</param>
    /// <param name="attribute">属性本地名。</param>
    /// <param name="fallback">缺省毫米数。</param>
    /// <returns>校验后的毫米值。</returns>
    internal static double Millimeters(XElement? element, string attribute, double fallback)
    {
        if (element?.Attribute(W + attribute) is not { } value) return fallback;
        if (!int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int twips) || twips is < 0 or > 144000)
            throw new InvalidDataException("DOCX 中的纸张、边距或表格尺寸无效。");
        return twips * 25.4 / 1440;
    }
}
