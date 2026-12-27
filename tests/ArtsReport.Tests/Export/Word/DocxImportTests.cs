using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using ArtsReport.Core;
using ArtsReport.Export.Word;
using ArtsReport.Export.Word.Import;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.Word;

/// <summary>验证普通 DOCX 转换到报表模型后的编辑、布局及输入拒绝行为。</summary>
public sealed class DocxImportTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>通过真实 DOCX 导出、显式导入及再次布局，验证嵌套文本框、两种纸张和单元格均保留为静态文字。</summary>
    /// <returns>两次输出之间的模型回读任务。</returns>
    [Fact]
    public async Task ReadsActualWordExportAndKeepsStaticValuesEditable()
    {
        var layout = new ReportLayoutDocument
        {
            Pages =
            [
                new() { Width = 210, Height = 297, Bands = [new() { Components =
                    [new() { Bounds = new(20, 25, 80, 15), FontFamily = "Arial", Bold = true, FontSize = 14,
                        Content = new TextLayoutContent { Text = "合同 [Order.No]", HorizontalAlignment = TextHorizontalAlignment.Center } }] }] },
                new() { Width = 297, Height = 210, Bands = [new() { Components =
                    [new() { Bounds = new(15, 35, 90, 12), Content = new TableLayoutContent
                    {
                        ColumnWidths = [30, 60],
                        Rows = [new() { Height = 12, Cells = [new() { Text = "[1+2]" }, new() { Text = "明细", Background = "#FEDCBA" }] }],
                    } }] }] },
            ],
        };
        var docx = await new DocxReportExporter().RenderAsync(new() { Format = RenderFormat.Docx, LayoutDocument = layout });
        using (var package = WordprocessingDocument.Open(new MemoryStream(docx.Content), false))
            Assert.NotNull(package.MainDocumentPart?.Document.Body);
        var result = new DocxReportImporter().Import(docx.Content);
        Assert.NotEmpty(result.Diagnostics);
        var report = result.Document;
        Assert.Equal(2, report.Pages.Count);
        Assert.Equal(210, report.Pages[0].Settings.Width, 1);
        Assert.Equal(PageOrientation.Landscape, report.Pages[1].Settings.Orientation);
        var paragraph = Assert.Single(report.Pages[0].Bands.SelectMany(b => b.Components).OfType<TextObject>());
        Assert.Equal("合同 [Order.No]", paragraph.Text);
        Assert.False(paragraph.AllowExpressions);
        Assert.True(paragraph.Bold);
        Assert.Equal(14d, paragraph.FontSize);
        Assert.Equal(TextHorizontalAlignment.Center, paragraph.HorizontalAlignment);
        var table = Assert.Single(report.Pages[1].Bands.SelectMany(b => b.Components).OfType<TableObject>());
        Assert.Equal(2, table.Columns.Count);
        Assert.Equal(2, table.Columns[1].Width / table.Columns[0].Width, 2);
        Assert.All(table.Rows[0].Cells, cell => Assert.False(cell.AllowExpressions));
        Assert.Equal("[1+2]", table.Rows[0].Cells[0].Text);
        Assert.Equal("#FEDCBA", table.Rows[0].Cells[1].Background);
        paragraph.Text += " [静态编辑]";
        var prepared = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            EvaluateExpression = (_, _) => throw new InvalidOperationException("导入正文不得执行表达式"),
        });
        var contents = prepared.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Components).Select(c => c.Content).ToList();
        Assert.Equal(paragraph.Text, Assert.Single(contents.OfType<TextLayoutContent>()).Text);
        Assert.Equal("[1+2]", Assert.Single(contents.OfType<TableLayoutContent>()).Rows[0].Cells[0].Text);
        Assert.Empty(report.ScriptCode);
        Assert.Empty(report.DataSources);
    }

    /// <summary>解析普通段落、制表符、软换行、手动分页和矩形跨格。</summary>
    [Fact]
    public void ImportsParagraphBreaksAndMergedGrid()
    {
        const string body = """
            <w:p><w:r><w:rPr><w:i/><w:color w:val="005599"/><w:sz w:val="25"/></w:rPr>
            <w:t>第一页</w:t><w:tab/><w:t>条目</w:t><w:br/><w:t>换行</w:t><w:br w:type="page"/><w:t>第二页</w:t></w:r></w:p>
            <w:tbl><w:tblGrid><w:gridCol w:w="720"/><w:gridCol w:w="720"/><w:gridCol w:w="1440"/></w:tblGrid>
            <w:tr><w:tc><w:tcPr><w:gridSpan w:val="2"/><w:vMerge w:val="restart"/></w:tcPr><w:p><w:r><w:t>合并</w:t></w:r></w:p></w:tc><w:tc><w:p/></w:tc></w:tr>
            <w:tr><w:tc><w:tcPr><w:gridSpan w:val="2"/><w:vMerge/></w:tcPr><w:p/></w:tc><w:tc><w:p><w:r><w:t>尾格</w:t></w:r></w:p></w:tc></w:tr>
            </w:tbl><w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:left="1440"/></w:sectPr>
            """;
        var report = new DocxReportImporter().Import(Package(body)).Document;
        Assert.Equal(2, report.Pages.Count);
        Assert.Equal(215.9, report.Pages[0].Settings.Width, 1);
        Assert.Equal(25.4, report.Pages[0].Settings.LeftMargin, 1);
        var first = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("第一页\t条目\n换行", first.Text);
        Assert.True(first.Italic);
        Assert.Equal(12.5, first.FontSize);
        Assert.Equal("#005599", first.Foreground);
        Assert.Equal("第二页", Assert.IsType<TextObject>(report.Pages[1].Bands[0].Components[0]).Text);
        var table = Assert.IsType<TableObject>(report.Pages[1].Bands[1].Components[0]);
        Assert.Equal(2, table.Rows[0].Cells[0].ColumnSpan);
        Assert.Equal(2, table.Rows[0].Cells[0].RowSpan);
        Assert.Equal("尾格", Assert.Single(table.Rows[1].Cells).Text);
    }

    /// <summary>即使正文未引用，也拒绝包内外部关系、宏、路径越界和重复部件。</summary>
    [Fact]
    public void RejectsUnsafePartsAndExternalRelationships()
    {
        var importer = new DocxReportImporter();
        foreach (var (name, content) in new[]
        {
            ("word/vbaProject.bin", "data"),
            ("word/embeddings/object.xml", "<object/>"),
            ("../word/evil.xml", "<anything/>"),
            ("WORD/DOCUMENT.XML", "<duplicate/>"),
            ("word/_rels/header1.xml.rels", $"<Relationships xmlns=\"{Relationships}\"><Relationship Id=\"rId1\" Type=\"link\" TargetMode=\"External\" Target=\"https://example.org/\"/></Relationships>"),
            ("word/_rels/document.xml.rels", $"<Relationships xmlns=\"{Relationships}\"><Relationship Id=\"rId1\" Type=\"link\" Target=\"../../escape.xml\"/></Relationships>"),
            ("word/styles.xml", "<!DOCTYPE foo [<!ENTITY x SYSTEM 'file:///unused'>]><foo>&x;</foo>"),
        })
            Assert.Throws<InvalidDataException>(() => importer.Import(Package("<w:p/>", name, content)));
    }

    /// <summary>拒绝活动域代码、XML 超深嵌套、无界跨格、过量内容及错误文件，不吞取消。</summary>
    [Fact]
    public void RejectsUnboundedAndActiveDocumentsAndHonorsCancellation()
    {
        var importer = new DocxReportImporter();
        foreach (string content in new[]
        {
            "<w:altChunk/>", "<w:p><w:r><w:instrText>INCLUDETEXT</w:instrText></w:r></w:p>",
            "<w:tbl><w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"2147483647\"/></w:tcPr><w:p/></w:tc></w:tr></w:tbl>",
            "<w:tbl><w:tr><w:tc><w:tcPr><w:vMerge/></w:tcPr><w:p/></w:tc></w:tr></w:tbl>",
            string.Concat(Enumerable.Repeat("<w:x>", 70)) + string.Concat(Enumerable.Repeat("</w:x>", 70)),
            "<w:p><w:r><w:t>" + new string('a', 32769) + "</w:t></w:r></w:p>",
        })
            Assert.Throws<InvalidDataException>(() => importer.Import(Package(content)));
        Assert.Throws<InvalidDataException>(() => importer.Import(new byte[16 * 1024 * 1024 + 1]));
        Assert.Throws<InvalidDataException>(() => importer.Import("not-docx"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => importer.Import(Package("<w:p/>", "word/other.xml", new string('x', 8 * 1024 * 1024 + 1))));
        Assert.Throws<OperationCanceledException>(() => importer.Import(Package("<w:p/>"), new CancellationToken(true)));
    }

    /// <summary>构造最小真实 OPC 包，在指定位置加入单一待检查的部件。</summary>
    /// <param name="body">WordprocessingML 正文。</param>
    /// <param name="extraName">可选附加部件。</param>
    /// <param name="extra">附加内容。</param>
    /// <returns>可独立读取的 ZIP 字节。</returns>
    private static byte[] Package(string body, string? extraName = null, string? extra = null)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Add("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            Add("_rels/.rels", $"""<Relationships xmlns="{Relationships}"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            Add("word/document.xml", $"""<w:document xmlns:w="{W}"><w:body>{body}</w:body></w:document>""");
            if (extraName != null) Add(extraName, extra!);

            void Add(string name, string text)
            {
                using var output = zip.CreateEntry(name).Open();
                output.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return stream.ToArray();
    }
}
