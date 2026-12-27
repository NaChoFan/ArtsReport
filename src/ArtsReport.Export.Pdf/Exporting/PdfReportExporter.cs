using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Pdf;

/// <summary>
/// 提供 PDF 报表导出能力。
/// </summary>
public sealed class PdfReportExporter : IReportRenderer
{
    /// <summary>获取或设置当前导出器使用的 PDF 文档级选项。</summary>
    public PdfExportOptions Options { get; set; } = new();

    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Pdf;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (prepared, effectiveOptions) = Prepare(context, Options, cancellationToken);
        byte[] content = SkiaPdfWriter.Write(prepared, context, effectiveOptions, cancellationToken);

        return Task.FromResult(new RenderResult(RenderFormat.Pdf, "application/pdf", content));
    }

    /// <summary>为本机和浏览器统一筛选页面并提取导出专用的签名域。</summary>
    /// <param name="context">保留原始准备结果的输出请求。</param>
    /// <param name="defaults">未指定本次选项时使用的配置。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>实际可见的页面内容和合并签名域后的选项。</returns>
    internal static (ReportLayoutDocument Layout, PdfExportOptions Options) Prepare(RenderContext context,
        PdfExportOptions defaults, CancellationToken cancellationToken)
    {
        PdfExportOptions effectiveOptions = context.FormatOptions as PdfExportOptions ?? defaults;
        var prepared = context.LayoutDocument;
        if (context.Purpose == RenderPurpose.Export)
        {
            prepared = prepared.ForOutput(context.Purpose, cancellationToken, includeSignatureFields: true);
            effectiveOptions = PdfSignatureFieldCollector.Collect(prepared, effectiveOptions, cancellationToken);
        }
        return (prepared.ForOutput(context.Purpose, cancellationToken), effectiveOptions);
    }
}
