using ArtsReport.Rendering;

namespace ArtsReport.Export.Word;

/// <summary>将分页布局文档导出为无需 Office 参与生成的 Word Open XML 文档。</summary>
public sealed class DocxReportExporter : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Docx;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] content = DocxDocumentWriter.Write(context.LayoutDocument.ForOutput(context.Purpose, cancellationToken), context.Title, cancellationToken);
        return Task.FromResult(new RenderResult(
            RenderFormat.Docx,
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            content));
    }
}
