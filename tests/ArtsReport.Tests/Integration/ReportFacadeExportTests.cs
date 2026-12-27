using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>验证业务门面实际生成导出内容，而不是仅接受格式枚举。</summary>
public sealed class ReportFacadeExportTests
{
    private const string Template = """
        {"name":"集成导出","dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"name":"Page1","bands":[{"name":"Data","kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Name","width":70,"height":10,"expression":"[Fields.Name]"},{"$type":"text","name":"Amount","left":80,"width":40,"height":10,"expression":"[Fields.Amount]"}]}]}]}
        """;

    /// <summary>四种原先遗漏的格式必须走实际导出器，保留中文业务数据及金额。</summary>
    [Theory]
    [InlineData(RenderFormat.Xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [InlineData(RenderFormat.Docx, "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData(RenderFormat.Csv, "text/csv")]
    [InlineData(RenderFormat.Svg, "image/svg+xml")]
    public async Task AdditionalFormatsExportRegisteredBusinessData(RenderFormat format, string mediaType)
    {
        using Report report = new();
        await report.LoadContentAsync(Template, "integration.json");
        report.RegisterData("Items", new[] { "真实商品" }, name => new Dictionary<string, object?>
        {
            ["Name"] = name, ["Amount"] = 12.5m,
        });
        RenderResult result = await report.RenderAsync(format);
        Assert.Equal(format, result.Format);
        Assert.StartsWith(mediaType, result.ContentType);
        Assert.NotEmpty(result.Content);

        if (format is RenderFormat.Xlsx or RenderFormat.Docx)
        {
            using MemoryStream stream = new(result.Content);
            using ZipArchive archive = new(stream, ZipArchiveMode.Read);
            string entryName = format == RenderFormat.Xlsx ? "xl/worksheets/sheet1.xml" : "word/document.xml";
            using Stream entry = archive.GetEntry(entryName)!.Open();
            XDocument document = XDocument.Load(entry);
            Assert.Contains("真实商品", document.ToString());
            Assert.Contains("12.5", document.ToString());
            if (format == RenderFormat.Xlsx)
            {
                XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                Assert.Contains(document.Descendants(spreadsheet + "c"), cell =>
                    (string?)cell.Attribute("t") != "inlineStr" && (string?)cell.Element(spreadsheet + "v") == "12.5");
            }
        }
        else
        {
            string content = Encoding.UTF8.GetString(result.Content);
            Assert.Contains("真实商品", content);
            Assert.Contains("12.5", content);
            if (format == RenderFormat.Svg) Assert.Equal("svg", XDocument.Parse(content).Root!.Name.LocalName);
        }
    }
}
