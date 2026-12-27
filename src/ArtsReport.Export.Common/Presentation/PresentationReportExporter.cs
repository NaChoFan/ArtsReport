using System.IO.Compression;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Presentation;

/// <summary>将准备好的报表物理页转换为可编辑的 PowerPoint 或 OpenDocument 演示文稿。</summary>
public sealed class PresentationReportExporter : IReportRenderer
{
    /// <summary>创建指定格式的演示文稿导出器。</summary>
    /// <param name="format">仅支持 PPTX 和 ODP。</param>
    /// <exception cref="ArgumentOutOfRangeException">传入了其他导出格式。</exception>
    public PresentationReportExporter(RenderFormat format)
    {
        Format = format is RenderFormat.Pptx or RenderFormat.Odp ? format
            : throw new ArgumentOutOfRangeException(nameof(format), "演示文稿仅支持 PPTX 和 ODP。");
    }

    /// <inheritdoc />
    public RenderFormat Format { get; }

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var document = context.LayoutDocument.ForOutput(context.Purpose, cancellationToken);
        IReadOnlyList<ReportLayoutPage> pages = document.Pages.Count == 0
            ? [new ReportLayoutPage { Width = 210, Height = 297 }] : document.Pages;
        foreach (var page in pages)
        {
            if (!double.IsFinite(page.Width) || !double.IsFinite(page.Height) || page.Width <= 0 || page.Height <= 0)
                throw new ReportRenderingException("演示文稿页面宽高必须是正的有限毫米值。");
        }

        using var stream = new MemoryStream();
        string mime;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var package = new PresentationPackage(archive, Format, cancellationToken);
            if (Format == RenderFormat.Pptx)
            {
                mime = PptxWriter.Mime;
                new PptxWriter(package).Write(context, pages);
            }
            else
            {
                mime = OdpWriter.Mime;
                new OdpWriter(package).Write(context, pages);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new RenderResult(Format, mime, stream.ToArray()));
    }
}
