using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>将统一准备布局写成原生OpenDocument Spreadsheet工作簿，不依赖本机Office或数据库。</summary>
public sealed class OdsReportExporter : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Ods;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new RenderResult(RenderFormat.Ods, OdsWorkbookWriter.MediaType,
            OdsWorkbookWriter.Write(context, cancellationToken)));
    }
}
