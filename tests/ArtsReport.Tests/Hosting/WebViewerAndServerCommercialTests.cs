using System.Text;
using ArtsReport.Core;
using ArtsReport.Scripting;
using ArtsReport.Serialization;
using ArtsReport.Server;
using ArtsReport.Viewer.Web;

namespace ArtsReport.Tests.Hosting;

/// <summary>
/// 验证商业级 Web 交互查看器（工具栏、大纲目录树、搜索、缩放、导出菜单）以及 Server 扩展格式导出服务。
/// </summary>
public sealed class WebViewerAndServerCommercialTests
{
    /// <summary>验证 WebReportPreviewService 默认保持静态输出，启用交互模式后输出完整商业查看器外壳。</summary>
    [Fact]
    public async Task WebViewerSupportsInteractiveToolbarOutlinesSearchZoomAndExportMenu()
    {
        ReportDocument report = new()
        {
            Name = "年度报表",
            Pages =
            [
                new ReportPage
                {
                    OutlineExpression = "\"总览页\"",
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 20,
                            Components =
                            [
                                new TextObject { Text = "营收分析明细", Bookmark = "rev-1", OutlineExpression = "\"营收章节\"", Width = 80, Height = 10 },
                            ],
                        },
                    ],
                },
            ],
        };

        BasicReportExpressionEvaluator evaluator = new();
        WebReportPreviewService service = new();

        // 默认静态预览保持兼容，不注入工具栏脚本。
        WebReportPreviewResult staticResult = await service.PreviewAsync(report, new WebReportPreviewOptions
        {
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });
        Assert.Equal(1, staticResult.PageCount);
        Assert.Equal(1, staticResult.OutlineCount);
        Assert.DoesNotContain("data-ar-viewer=\"interactive\"", staticResult.Html, StringComparison.Ordinal);

        // 启用交互查看器模式。
        WebReportPreviewResult interactive = await service.PreviewAsync(report, new WebReportPreviewOptions
        {
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
            EnableInteractiveToolbar = true,
            ExportEndpoints =
            {
                ["PDF"] = "/api/reports/export/pdf",
                ["ODS"] = "/api/reports/export/ods",
                ["XML"] = "/api/reports/export/xml",
            },
        });
        Assert.Contains("data-ar-viewer=\"interactive\"", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"ar-outline\"", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("总览页", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("#bookmark-rev-1", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"ar-search\"", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("id=\"ar-zoom-in\"", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("/api/reports/export/ods", interactive.Html, StringComparison.Ordinal);
        Assert.Contains("@media print", interactive.Html, StringComparison.Ordinal);
    }

    /// <summary>验证 ServerReportRenderService 新增的 ODS、RTF、ODT、XML 导出入口。</summary>
    [Fact]
    public async Task ServerRenderServiceExportsOdsRtfOdtAndXmlFormats()
    {
        ReportDocument template = new()
        {
            Name = "ServerMultiFormat",
            Pages =
            [
                new ReportPage
                {
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 20,
                            Components = [new TextObject { Text = "服务端多格式导出", Bold = true, Width = 80, Height = 10 }],
                        },
                    ],
                },
            ],
        };

        using MemoryStream ms = new();
        await new JsonReportTemplateSerializer().WriteAsync(template, ms, new ReportSaveOptions());
        string jsonTemplate = Encoding.UTF8.GetString(ms.ToArray());

        ServerReportRenderRequest request = new()
        {
            TemplateContent = jsonTemplate,
            TemplateFileName = "sample.artsreport.json",
        };
        ServerReportRenderService service = new();

        ServerReportRenderResult ods = await service.ExportOdsAsync(request);
        Assert.Equal("report.ods", ods.FileName);
        Assert.Equal("application/vnd.oasis.opendocument.spreadsheet", ods.ContentType);
        Assert.True(ods.Content.Length > 200);

        ServerReportRenderResult rtf = await service.ExportRtfAsync(request);
        Assert.Equal("report.rtf", rtf.FileName);
        Assert.Equal("application/rtf", rtf.ContentType);
        Assert.StartsWith(@"{\rtf1", Encoding.ASCII.GetString(rtf.Content), StringComparison.Ordinal);

        ServerReportRenderResult odt = await service.ExportOdtAsync(request);
        Assert.Equal("report.odt", odt.FileName);
        Assert.Equal("application/vnd.oasis.opendocument.text", odt.ContentType);
        Assert.True(odt.Content.Length > 200);

        ServerReportRenderResult xml = await service.ExportXmlAsync(request);
        Assert.Equal("report.xml", xml.FileName);
        Assert.Contains("Excel.Sheet", Encoding.UTF8.GetString(xml.Content), StringComparison.Ordinal);
    }
}
