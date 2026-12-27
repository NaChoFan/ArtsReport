using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Application;
using ArtsReport.Core;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Rendering.Transport;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Export;

/// <summary>
/// 验证 PDF 书签大纲与标准安全加密、SpreadsheetML XML 报表导出、RTF/ODT 导出与 Transport 传输管线。
/// </summary>
public sealed class CommercialExportAndTransportTests
{
    /// <summary>验证 PDF 注入原生书签大纲与 ISO 32000-1 V2/R3 128 位密码权限加密。</summary>
    [Fact]
    public async Task PdfSupportsNativeOutlinesAndStandardEncryptionWithPermissions()
    {
        ReportDocument report = new()
        {
            Name = "SecureReport",
            Pages =
            [
                new ReportPage
                {
                    OutlineExpression = "\"财务汇总\"",
                    Bands =
                    [
                        new ReportBand
                        {
                            Kind = ReportBandKind.ReportTitle,
                            Height = 20,
                            Components = [new TextObject { Text = "机密报表正文", OutlineExpression = "\"第一章\"", Width = 80, Height = 10 }],
                        },
                    ],
                },
            ],
        };

        BasicReportExpressionEvaluator evaluator = new();
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            EvaluateExpression = (expr, ctx) => evaluator.Evaluate(expr, new ExpressionEvaluationOptions { ExecutionContext = ctx }),
        });

        PdfReportExporter exporter = new();

        // 1. 仅启用书签大纲。
        RenderResult outlined = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Pdf,
            Title = "大纲测试",
            FormatOptions = new PdfExportOptions { IncludeOutlines = true },
        });
        string outlinedAscii = Encoding.Latin1.GetString(outlined.Content);
        Assert.Contains("/Type /Outlines", outlinedAscii, StringComparison.Ordinal);
        Assert.Contains("/PageMode /UseOutlines", outlinedAscii, StringComparison.Ordinal);
        Assert.Contains("<FEFF", outlinedAscii, StringComparison.Ordinal);

        // 2. 启用用户/所有者密码及只读权限（仅允许打印，禁止复制修改）。
        RenderResult encrypted = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Pdf,
            Title = "加密测试",
            FormatOptions = new PdfExportOptions
            {
                UserPassword = "user123",
                OwnerPassword = "owner456",
                Permissions = PdfPermissions.AllowPrint,
                IncludeOutlines = true,
            },
        });
        string encryptedAscii = Encoding.Latin1.GetString(encrypted.Content);
        Assert.StartsWith("%PDF-1.4", encryptedAscii, StringComparison.Ordinal);
        Assert.Contains("/Filter /Standard /V 2 /R 3 /Length 128", encryptedAscii, StringComparison.Ordinal);
        Assert.Contains("/Encrypt ", encryptedAscii, StringComparison.Ordinal);
        Assert.Contains("/ID [", encryptedAscii, StringComparison.Ordinal);
        // 加密后的书签标题与内容流均被 RC4 加密，不再以明文 FEFF 标题出现。
        Assert.DoesNotContain("<FEFF8D2252A1", encryptedAscii, StringComparison.Ordinal);
    }

    /// <summary>验证默认渲染工厂支持新报表 XML、RTF 与 ODT 导出并产出有效结构。</summary>
    [Fact]
    public async Task DefaultRenderServiceExportsXmlRtfAndOdtDocuments()
    {
        ReportDocument report = new()
        {
            Name = "QuarterlyReport",
            Author = "ArtsReport",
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
                            Components =
                            [
                                new TextObject { Text = "季度财务报告", Bold = true, FontSize = 14, Width = 80, Height = 10 },
                                new TextObject { Text = "99.5", Expression = "99.5", Top = 10, Width = 40, Height = 8 },
                            ],
                        },
                        new ReportBand
                        {
                            Kind = ReportBandKind.Data,
                            Height = 30,
                            Components =
                            [
                                new TableObject
                                {
                                    Width = 100,
                                    Height = 20,
                                    Columns = [new TableColumn { Width = 50 }, new TableColumn { Width = 50 }],
                                    Rows =
                                    [
                                        new TableRow { Height = 10, Cells = [new TableCell { Text = "项目", Bold = true }, new TableCell { Text = "金额", Bold = true }] },
                                        new TableRow { Height = 10, Cells = [new TableCell { Text = "服务费" }, new TableCell { Text = "1200" }] },
                                    ],
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        ReportRenderService renderService = ReportRenderServiceFactory.CreateDefault();

        // 1. 新报表 XML 表格导出（SpreadsheetML）。
        RenderResult xmlResult = await renderService.RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Xml, Title = "季度报告" });
        string xmlText = Encoding.UTF8.GetString(xmlResult.Content);
        Assert.Contains("mso-application progid=\"Excel.Sheet\"", xmlText, StringComparison.Ordinal);
        XDocument xmlDoc = XDocument.Parse(xmlText);
        Assert.Contains(xmlDoc.Descendants(), e => e.Name.LocalName == "Worksheet");
        Assert.Contains(xmlDoc.Descendants(), e => e.Name.LocalName == "Data" && e.Value == "季度财务报告");
        Assert.Contains(xmlDoc.Descendants(), e => e.Name.LocalName == "Data" && e.Value == "服务费");

        // 2. RTF 富文本导出。
        RenderResult rtfResult = await renderService.RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Rtf, Title = "季度报告" });
        string rtfText = Encoding.ASCII.GetString(rtfResult.Content);
        Assert.StartsWith(@"{\rtf1\ansi", rtfText, StringComparison.Ordinal);
        Assert.Contains(@"\trowd", rtfText, StringComparison.Ordinal);
        Assert.Contains(@"\u", rtfText, StringComparison.Ordinal);

        // 3. ODT 原生文档导出。
        RenderResult odtResult = await renderService.RenderAsync(new RenderContext { LayoutDocument = layout, Format = RenderFormat.Odt, Title = "季度报告", Author = "ArtsReport" });
        using MemoryStream odtStream = new(odtResult.Content);
        using ZipArchive archive = new(odtStream, ZipArchiveMode.Read);
        ZipArchiveEntry? mimeEntry = archive.GetEntry("mimetype");
        Assert.NotNull(mimeEntry);
        using StreamReader mimeReader = new(mimeEntry.Open(), Encoding.ASCII);
        Assert.Equal("application/vnd.oasis.opendocument.text", mimeReader.ReadToEnd());
        XDocument odtContent = XDocument.Load(archive.GetEntry("content.xml")!.Open());
        Assert.Contains(odtContent.Descendants(), e => e.Name.LocalName == "table");
        Assert.Contains(odtContent.Descendants(), e => e.Name.LocalName == "p" && e.Value == "季度财务报告");
    }

    /// <summary>验证 FileSystem、Webhook 与 Email 传输插件及 ReportTransportService 调度与安全校验。</summary>
    [Fact]
    public async Task ReportTransportPipelineSendsToFileSystemWebhookAndEmailSafely()
    {
        RenderResult sample = new(RenderFormat.Pdf, "application/pdf", "%PDF-1.4\n%%EOF"u8.ToArray());
        string tempRoot = Path.Combine(Path.GetTempPath(), "artsreport-transport-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            HttpRequestMessage? capturedHttp = null;
            ReportEmailMessage? capturedEmail = null;

            ReportTransportService transportService = new(
            [
                new FileSystemReportTransport(tempRoot),
                new WebhookReportTransport((req, _) =>
                {
                    capturedHttp = req;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
                }),
                new EmailReportTransport((msg, _) =>
                {
                    capturedEmail = msg;
                    return Task.CompletedTask;
                }),
            ]);

            // FileSystem 正常落盘。
            ReportTransportResult fsResult = await transportService.SendAsync("FileSystem", sample, new ReportTransportContext
            {
                Target = tempRoot,
                FileName = "out.pdf",
            });
            Assert.True(File.Exists(fsResult.Destination));
            Assert.Equal(sample.Content.Length, fsResult.BytesSent);

            // FileSystem 拦截路径穿越。
            await Assert.ThrowsAsync<ReportRenderingException>(() => transportService.SendAsync("FileSystem", sample, new ReportTransportContext
            {
                Target = Path.Combine(tempRoot, "..", "escape.pdf"),
                FileName = "escape.pdf",
            }));

            // Webhook 推送。
            ReportTransportContext webhookCtx = new() { Target = "https://hooks.example.test/upload", FileName = "monthly.pdf" };
            webhookCtx.Metadata["X-Api-Key"] = "secret-key";
            ReportTransportResult hookResult = await transportService.SendAsync("Webhook", sample, webhookCtx);
            Assert.NotNull(capturedHttp);
            Assert.Equal("https://hooks.example.test/upload", hookResult.Destination);
            Assert.Contains("secret-key", capturedHttp.Headers.GetValues("X-Api-Key"));

            // Email 附件投递。
            ReportTransportResult emailResult = await transportService.SendAsync("Email", sample, new ReportTransportContext
            {
                Recipient = "finance@example.com; boss@example.com",
                Subject = "月度报表",
                Body = "请查收附件",
                FileName = "monthly.pdf",
            });
            Assert.NotNull(capturedEmail);
            Assert.Equal(2, capturedEmail.Recipients.Count);
            Assert.Equal("monthly.pdf", capturedEmail.AttachmentFileName);
            Assert.Equal(sample.Content.Length, emailResult.BytesSent);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
