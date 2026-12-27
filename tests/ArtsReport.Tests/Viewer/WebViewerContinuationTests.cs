using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Viewer.Web;

namespace ArtsReport.Tests.Viewer;

/// <summary>验证交互查看器只用本次授权记录重排，浏览器打印和宿主导出使用同一次断打结果。</summary>
public sealed class WebViewerContinuationTests
{
    /// <summary>按行定位并跳过旧记录，导出只拿重排后的布局，恢复整单不携带断打参数。</summary>
    /// <returns>整单、断打和恢复三次实际布局验证完成的任务。</returns>
    [Fact]
    public async Task RowContinuationAndRestoreKeepDownloadsBoundToTheDisplayedLayout()
    {
        var viewer = new WebReportPreviewService();
        var (report, options) = CreatePreview();
        var layouts = new List<ReportLayoutDocument>();
        options.CreateContinuationExportUrl = (format, layout) =>
        {
            Assert.Equal("PDF", format);
            layouts.Add(layout);
            return "/current?ticket=1&name=continued";
        };
        var whole = await viewer.PreviewAsync(report, options);
        Assert.Contains("id=\"ar-continuation\"", whole.Html);
        Assert.DoesNotContain("id=\"ar-restore\"", whole.Html);
        Assert.Contains("/whole", whole.Html);
        Assert.Empty(layouts);

        var fields = OffsetFields();
        fields["ar-continuation.mode"] = "row";
        fields["ar-continuation.row"] = "3";
        fields["ar-continuation.height"] = "5.5";
        var result = await viewer.PreviewContinuationAsync(report, options, fields);
        Assert.Contains("id=\"ar-restore\"", result.Html);
        Assert.Contains("id=\"ar-print\"", result.Html);
        Assert.Contains("距纸顶 23.5 毫米", result.Html);
        Assert.Contains("clip-path:inset(", result.Html);
        Assert.Contains("@page{margin:0}", result.Html);
        Assert.DoesNotContain("已印订单", result.Html);
        Assert.Contains("新增订单", result.Html);
        Assert.DoesNotContain("/whole", result.Html);
        Assert.Contains("/current?ticket=1&amp;name=continued", result.Html);
        var page = Assert.Single(Assert.Single(layouts).Pages);
        Assert.Equal(23.5, page.ContinuationTop);
        Assert.Equal(23.5, Assert.Single(page.Bands).Bounds.Top);

        var restored = await viewer.PreviewContinuationAsync(report, options, [new("ar-continuation.action", "restore")]);
        Assert.Equal(whole.Html, restored.Html);
        Assert.Contains("已印订单", restored.Html);
        Assert.Single(layouts);
        Assert.Equal(2, options.ExecutionContext.Tables.Single().Rows.Count);
    }

    /// <summary>按毫米定位，宿主未签发新地址或关闭打印时不显示对应按钮，普通预览不受前次断打影响。</summary>
    /// <returns>完成两条相互隔离的预览请求。</returns>
    [Fact]
    public async Task OffsetContinuationCannotReuseWholeReportDownloadsOrEnablePrinting()
    {
        var viewer = new WebReportPreviewService();
        var (report, options) = CreatePreview();
        options.ShowPrintButton = false;
        var result = await viewer.PreviewContinuationAsync(report, options, OffsetFields());
        Assert.Contains("距纸顶 12.5 毫米", result.Html);
        Assert.Contains("value=\"offset\" selected=\"selected\"", result.Html);
        Assert.DoesNotContain("id=\"ar-export-select\"", result.Html);
        Assert.DoesNotContain("id=\"ar-print\"", result.Html);
        Assert.DoesNotContain("/whole", result.Html);
        Assert.Contains("/whole", (await viewer.PreviewAsync(report, options)).Html);
    }

    /// <summary>未授权、静态输出和空表都不显示断打入口，直接伪造提交也不能重排。</summary>
    /// <returns>检查每种组合的工具栏和服务端拒绝结果。</returns>
    [Fact]
    public async Task ContinuationNeedsAuthorizationAndRealMasterRows()
    {
        var viewer = new WebReportPreviewService();
        var (report, options) = CreatePreview();
        foreach (var (interactive, enabled) in new[] { (false, true), (true, false), (true, true) })
        {
            options.EnableInteractiveToolbar = interactive;
            options.EnableContinuation = enabled;
            if (interactive && enabled) options.ExecutionContext.Tables.Single().Rows.Clear();
            Assert.DoesNotContain("id=\"ar-continuation\"", (await viewer.PreviewAsync(report, options)).Html);
            await Assert.ThrowsAsync<InvalidOperationException>(() => viewer.PreviewContinuationAsync(report, options, OffsetFields()));
        }
    }

    /// <summary>拒绝重复、缺失、非有限数字及无剩余记录的断打请求，任何失败均不签发下载链接。</summary>
    /// <returns>全部不合法请求完成并验证宿主回调次数的任务。</returns>
    [Fact]
    public async Task InvalidFormOrEmptyContinuationNeverPublishesExports()
    {
        var viewer = new WebReportPreviewService();
        var (report, options) = CreatePreview();
        options.CreateContinuationExportUrl = (_, _) => throw new InvalidOperationException("失败请求不应签发地址。");
        var fields = OffsetFields();
        // 宿主自有字段由宿主检查，这里明确重复断打记录数，不依赖字典的枚举顺序。
        var duplicate = fields.Append(KeyValuePair.Create("ar-continuation.skip", "0"));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => viewer.PreviewContinuationAsync(report, options, duplicate));
        fields["ar-continuation.mode"] = "row";
        await Assert.ThrowsAnyAsync<ArgumentException>(() => viewer.PreviewContinuationAsync(report, options, fields));
        fields = OffsetFields();
        fields["ar-continuation.top"] = "NaN";
        await Assert.ThrowsAnyAsync<ArgumentException>(() => viewer.PreviewContinuationAsync(report, options, fields));
        fields = OffsetFields();
        fields["ar-continuation.skip"] = "2";
        await Assert.ThrowsAsync<ReportLayoutException>(() => viewer.PreviewContinuationAsync(report, options, fields));
    }

    /// <summary>构造单个业务主表与两条可区分的测试记录，不访问外部服务。</summary>
    /// <returns>新模板和已授权交互式工具栏的请求选项。</returns>
    private static (ReportDocument Report, WebReportPreviewOptions Options) CreatePreview()
    {
        var report = new ReportDocument();
        report.Pages.Add(new ReportPage
        {
            Bands = [new ReportBand
            {
                Kind = ReportBandKind.Data, DataSourceName = "Orders", Height = 8,
                Components = [new TextObject { Expression = "Name", Width = 50, Height = 8 }],
            }],
        });
        var options = new WebReportPreviewOptions
        {
            EnableInteractiveToolbar = true,
            EnableContinuation = true,
            EvaluateExpression = (name, context) => context.GetCurrentFieldValue(name),
            ExportEndpoints = { ["PDF"] = "/whole" },
        };
        options.ExecutionContext.SetTable(new ReportDataTable("Orders",
        [
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "已印订单" }),
            new ReportDataRow(new Dictionary<string, object?> { ["Name"] = "新增订单" }),
        ]));
        return (report, options);
    }

    /// <summary>模拟浏览器按距纸顶毫米数提交，含一条由宿主自行处理的防伪字段。</summary>
    /// <returns>每次调用均可独立修改的同页表单。</returns>
    private static Dictionary<string, string> OffsetFields() => new()
    {
        ["host-token"] = "test",
        ["ar-continuation.action"] = "preview",
        ["ar-continuation.mode"] = "offset",
        ["ar-continuation.skip"] = "1",
        ["ar-continuation.top"] = "12.5",
    };
}
