using ArtsReport.AspNetCore.Designer;
using ArtsReport.AspNetCore.Storage;
using ArtsReport.Data;
using ArtsReport.Export.Common;
using ArtsReport.Integration.Designer;
using ArtsReport.Layout;
using ArtsReport.Printing.Core;
using ArtsReport.Rendering;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArtsReport.AspNetCore;

public sealed partial class WebReport
{
    /// <summary>创建嵌入式设计器。会话只保留模板、独立的预览快照和保存所需信息。</summary>
    /// <param name="token">取消生成设计快照。</param>
    /// <returns>适用于 MVC 和 Minimal API 的同源 iframe。</returns>
    public async Task<WebReportResult> DesignAsync(CancellationToken token = default)
    {
        string name = RequireName();
        ValidateSources();
        string? preview;
        try
        {
            preview = Report.CreateTablePreview(Report.Document, token, json, parameters);
        }
        catch (DesignerPreviewLimitException error)
        {
            throw new ReportDataSourceException(error.Message, error);
        }
        if (preview is not null)
            await ReportPreviewData.Parse(Report.Document, preview).ResolveAsync(Report.Document, token);
        else if (Report.Document.DataSources.Any(source => source.Enabled))
            throw new InvalidDataException("未能为全部启用的数据源生成设计样本。");

        string content = await Report.GetDesignerTemplateContentAsync(token);
        Func<HttpContext, string, CancellationToken, Task>? save = null;
        if (path is not null || SaveAsync is not null)
        {
            var storage = new TemplateStorage(name, path, create, legacy, references,
                json.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), SaveAsync);
            save = storage.SaveAsync;
        }

        return new WebReportResult(context =>
        {
            var sessions = context.RequestServices.GetRequiredService<DesignerSessions>();
            string html = sessions.Open(context, content, preview, save, name);
            return Results.Content(html, "text/html; charset=utf-8");
        });
    }

    /// <summary>按预览布局生成可直接在浏览器中显示的 HTML。</summary>
    /// <param name="token">取消准备和渲染。</param>
    /// <returns>HTML 响应。</returns>
    public async Task<WebReportResult> PreviewAsync(CancellationToken token = default)
    {
        ValidateSources();
        var result = await new HtmlReportRenderer().RenderAsync(new RenderContext
        {
            LayoutDocument = await Report.PrepareAsync(token),
            Title = Report.Document.Name,
            Purpose = Layout.Output.RenderPurpose.Preview
        }, token);
        return new WebReportResult(_ => Results.Bytes(result.Content, "text/html; charset=utf-8"));
    }

    /// <summary>导出 PDF、Excel 等报表文件，响应使用导出器提供的媒体类型。</summary>
    /// <param name="format">目标格式。</param>
    /// <param name="token">取消生成报表。</param>
    /// <returns>文件内容响应。</returns>
    public async Task<WebReportResult> ExportAsync(RenderFormat format, CancellationToken token = default)
    {
        ValidateSources();
        var result = await Report.RenderAsync(format, token);
        return new WebReportResult(_ => Results.Bytes(result.Content, result.ContentType));
    }

    /// <summary>一次排版，按业务需要返回 PNG 长图或逐页图片。</summary>
    /// <param name="paged">为真时按页返回，否则返回一张长图。</param>
    /// <param name="token">取消准备和输出。</param>
    /// <returns>按打印顺序排列的原始 PNG 字节数组。</returns>
    public async Task<IReadOnlyList<byte[]>> ExportImagesAsync(bool paged = false, CancellationToken token = default)
    {
        ValidateSources();
        var layout = await Report.PrepareAsync(token);
        if (!paged) return [await RenderPngAsync(layout, token)];

        var images = new List<byte[]>(layout.Pages.Count);
        foreach (var page in layout.Pages)
            images.Add(await RenderPngAsync(new ReportLayoutDocument { Pages = [page] }, token));
        return images;
    }

    /// <summary>获取服务器本机的打印队列。</summary>
    /// <param name="token">取消查询。</param>
    /// <returns>可用打印机列表。</returns>
    public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken token = default) =>
        Report.GetPrintersAsync(token);

    /// <summary>向服务端本机打印队列提交报表。业务方须自行授权打印。</summary>
    /// <param name="options">打印机及份数等设置。</param>
    /// <param name="token">取消提交。</param>
    /// <returns>打印提交结果。</returns>
    public Task<PrintResult> PrintAsync(PrintOptions options, CancellationToken token = default)
    {
        ValidateSources();
        return Report.PrintAsync(options, token);
    }

    /// <summary>输出前检查全部启用源均已由宿主绑定。</summary>
    private void ValidateSources()
    {
        RequireName();
        TemplateStorage.ValidateSources(Report.Document, references, json.Keys);
    }

    /// <summary>按当前兼容选项渲染已排版的页面。</summary>
    /// <param name="layout">完整报表或单页布局。</param>
    /// <param name="token">取消编码。</param>
    /// <returns>原始 PNG 数据。</returns>
    private async Task<byte[]> RenderPngAsync(ReportLayoutDocument layout, CancellationToken token)
    {
        var png = await new PngReportExporter().RenderAsync(new RenderContext
        {
            LayoutDocument = layout,
            Format = RenderFormat.Png,
            FormatOptions = legacy ? new PngPrintOptions { TruncatePaperPixels = true, UseWebQrLayout = true } : null
        }, token);
        return png.Content;
    }
}
