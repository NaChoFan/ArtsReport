using ArtsReport.Core;
using ArtsReport.Viewer.Web;

namespace ArtsReport.Tests.Viewer;

/// <summary>使用正式布局和 HTML 渲染验证交互工具栏、目录定位与请求间隔离。</summary>
public sealed class WebViewerInteractionTests
{
    /// <summary>验证带引号及特殊字符的书签、两页目录、导出选项与新工具栏能安全写入独立文档。</summary>
    /// <returns>报表完成排版并检查最终 HTML 后结束的任务。</returns>
    [Fact]
    public async Task InteractivePreviewIncludesEncodedNavigationTargetsAndEmbeddedControls()
    {
        var options = new WebReportPreviewOptions
        {
            EnableInteractiveToolbar = true,
            EvaluateExpression = (expression, _) => expression,
            ExportEndpoints = { ["<PDF>"] = "/export?name=\"abc\"&page=2" },
        };
        var result = await new WebReportPreviewService().PreviewAsync(CreateReport(), options);
        Assert.Equal(2, result.PageCount);
        Assert.Equal(2, result.OutlineCount);
        string html = result.Html;
        Assert.Contains("<details open><summary>", html);
        Assert.Contains("href=\"#page-2\" data-ar-page=\"2\" data-ar-top=\"0\"", html);
        Assert.Contains("href=\"#bookmark-二&amp;&quot;[]\" data-ar-page=\"2\" data-ar-top=\"", html);
        Assert.Contains("data-bookmark=\"二&amp;&quot;[]\"", html);
        Assert.Contains("data-printable=\"false\"", html);
        Assert.Contains("@media print{.report-component[data-printable=false]{display:none!important;", html);
        Assert.Contains("&lt;标题&gt;", html);
        Assert.Contains("&lt;PDF&gt;", html);
        Assert.Contains("/export?name=&quot;abc&quot;&amp;page=2", html);
        Assert.Contains("id=\"ar-page-input\" min=\"1\" max=\"2\"", html);
        Assert.Contains("id=\"ar-single\"", html);
        Assert.Contains("id=\"ar-fit-page\"", html);
        Assert.Contains("id=\"ar-fit-width\"", html);
        Assert.Contains("id=\"ar-whole-word\"", html);
        Assert.Contains("id=\"ar-match-case\"", html);
        Assert.Contains("role=\"status\" aria-live=\"polite\"></span>", html);
        Assert.Contains("document.currentScript.previousElementSibling", html);
        Assert.Contains("@media print", html);
        Assert.DoesNotContain("<script src=", html);
    }

    /// <summary>连续生成不同配置，检查精简工具栏与静态页面不会继承上一个请求的状态。</summary>
    /// <returns>三种请求的 HTML 与页面内容都核对后结束的任务。</returns>
    [Fact]
    public async Task OptionalGroupsAndExportEntriesArePerPreviewAndStaticHtmlIsUnwrapped()
    {
        var viewer = new WebReportPreviewService();
        var report = CreateReport();
        var options = new WebReportPreviewOptions
        {
            EnableInteractiveToolbar = true,
            ShowSearch = false,
            ShowZoom = false,
            ShowOutlinePanel = false,
            ShowPrintButton = false,
            EvaluateExpression = (expression, _) => expression,
            ExportEndpoints = { ["私有入口"] = "/special-download" },
        };
        var reduced = await viewer.PreviewAsync(report, options);
        Assert.Contains("/special-download", reduced.Html);
        foreach (string id in new[] { "ar-search", "ar-zoom-in", "ar-fit-width", "ar-outline", "ar-print" })
        {
            Assert.DoesNotContain($"id=\"{id}\"", reduced.Html);
        }

        var regular = await viewer.PreviewAsync(report, new WebReportPreviewOptions { EnableInteractiveToolbar = true });
        Assert.DoesNotContain("/special-download", regular.Html);
        Assert.Contains("id=\"ar-search\"", regular.Html);
        Assert.Contains("id=\"ar-zoom-in\"", regular.Html);
        Assert.Contains("id=\"ar-print\"", regular.Html);
        var plain = await viewer.PreviewAsync(report);
        Assert.DoesNotContain("ar-toolbar", plain.Html);
        Assert.DoesNotContain("<script>", plain.Html);
        Assert.Contains("id=\"page-2\"", plain.Html);
        Assert.Contains("data-bookmark=\"二&amp;&quot;[]\"", plain.Html);
        Assert.Contains("data-printable=\"false\"", plain.Html);
    }

    /// <summary>构造带物理页和组件级目录的报表，确保名称只能作为纯文本渲染。</summary>
    /// <returns>独立的两页报表模板，每个标题带都包含一个文本组件。</returns>
    private static ReportDocument CreateReport()
    {
        var report = new ReportDocument();
        foreach (string label in new[] { "一", "二" })
        {
            report.Pages.Add(new ReportPage
            {
                Name = label,
                OutlineExpression = label,
                Bands =
                [
                    new ReportBand
                    {
                        Kind = ReportBandKind.ReportTitle,
                        Height = 30,
                        Components =
                        [
                            new TextObject
                            {
                                Text = label, Top = 10, Width = 50, Height = 12,
                                Bookmark = label + "&\"[]", OutlineExpression = "<标题>",
                                Exportable = label == "一", Printable = label == "一",
                            },
                        ],
                    },
                ],
            });
        }
        return report;
    }
}
