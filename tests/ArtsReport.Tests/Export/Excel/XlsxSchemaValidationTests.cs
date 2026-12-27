using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using ArtsReport.Core;
using ArtsReport.Export.Excel;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Export.Excel;

/// <summary>使用独立 Open XML SDK 校验完整导出包，避免测试只验证自己预期的 XML 字符串。</summary>
public sealed class XlsxSchemaValidationTests
{
    /// <summary>供设计器与HTTP链路验证打印策略，同时确认这些非可信入口没有启用公式。</summary>
    internal static void AssertPrintPolicy(byte[] content, bool fitToPage)
    {
        AssertValid(content);
        using MemoryStream stream = new(content);
        using System.IO.Compression.ZipArchive archive = new(stream, System.IO.Compression.ZipArchiveMode.Read);
        using Stream xml = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var document = System.Xml.Linq.XDocument.Load(xml);
        System.Xml.Linq.XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var setup = Assert.Single(document.Descendants(s + "pageSetup"));
        Assert.Equal(fitToPage ? "1" : "0", setup.Attribute("fitToWidth")?.Value);
        Assert.Equal(fitToPage ? "1" : "0", setup.Attribute("fitToHeight")?.Value);
        Assert.Equal(fitToPage ? null : "100", setup.Attribute("scale")?.Value);
        Assert.Empty(document.Descendants(s + "f"));
    }

    /// <summary>负向样本证明校验入口确实拒绝非法结构，而不是只验证 ZIP 能否打开。</summary>
    [Fact]
    public async Task ValidatorRejectsInvalidWorkbookChild()
    {
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new() });
        using MemoryStream stream = new();
        stream.Write(result.Content);
        stream.Position = 0;
        using (SpreadsheetDocument workbook = SpreadsheetDocument.Open(stream, true))
        {
            // Row 只能出现在工作表数据内，放入 Workbook 根节点是明确的架构错误。
            workbook.WorkbookPart!.Workbook.AppendChild(new DocumentFormat.OpenXml.Spreadsheet.Row());
            workbook.WorkbookPart.Workbook.Save();
        }
        var error = Assert.Throws<Xunit.Sdk.TrueException>(() => AssertValid(stream.ToArray()));
        Assert.Contains("/xl/workbook.xml", error.Message);
    }

    /// <summary>混合绘图、部分边框、多段文字、表格和空工作表均应符合 Office 2019 文档架构。</summary>
    [Theory]
    [InlineData(ChartKind.Bar)]
    [InlineData(ChartKind.Line)]
    [InlineData(ChartKind.Pie)]
    public async Task MixedWorkbookPassesIndependentSchemaValidation(ChartKind kind)
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
        ReportLayoutDocument layout = new() { Pages = [new() { Bands = [new() { Components = [
            new() { Bounds = new(0, 0, 40, 20), FontSize = 14, Background = "#EEEEEE",
                BorderLines = ReportBorderLines.Left | ReportBorderLines.Bottom,
                Content = new TextLayoutContent { Text = "首行\n\n末行", LineHeight = 1.5, Angle = 20 } },
            new() { Bounds = new(0, 0, 40, 20), Content = new ShapeLayoutContent { FillColor = "#FF0000" } },
            new() { Bounds = new(50, 0, 20, 15), Content = new PictureLayoutContent { Source = pixel, PaddingLeft = .25 } },
            new() { Bounds = new(0, 30, 60, 30), Content = new ChartLayoutContent { Title = "校验图表", Kind = kind,
                Points = [new() { Category = "甲", Value = 1 }, new() { Category = "乙", Value = 2 }] } },
            new() { Bounds = new(0, 65, 60, 16), Content = new TableLayoutContent { Rows = [
                new() { Height = 8, Cells = [new() { Text = "表头" }] }, new() { Height = 8, Cells = [new() { Text = "数据" }] }] } }
        ] }] }, new()] };
        var result = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout });
        AssertValid(result.Content);
    }

    /// <summary>只读校验完整导出结果；供功能回归复用，错误保留部件和节点路径。</summary>
    internal static void AssertValid(byte[] content)
    {
        using MemoryStream stream = new(content);
        using SpreadsheetDocument workbook = SpreadsheetDocument.Open(stream, false);
        OpenXmlValidator validator = new(FileFormatVersions.Office2019);
        string[] errors = validator.Validate(workbook).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").ToArray();
        Assert.True(errors.Length == 0, string.Join(Environment.NewLine, errors));
    }
}
