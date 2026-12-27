using ArtsReport.Rendering;

namespace ArtsReport.Export.Excel;

/// <summary>
/// 将分页布局文档导出为 Excel Open XML 工作簿，每个报表页面对应一个工作表。
/// </summary>
public sealed class XlsxReportExporter : IReportRenderer
{
    /// <inheritdoc />
    public RenderFormat Format => RenderFormat.Xlsx;

    /// <inheritdoc />
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        // 策略仅属于本次调用，不能把一个租户的公式权限保存在共享导出器上。
        XlsxExportOptions options = context.FormatOptions as XlsxExportOptions ?? new();
        byte[] content = XlsxWorkbookWriter.Write(context.LayoutDocument.ForOutput(context.Purpose, cancellationToken), cancellationToken, options);
        return Task.FromResult(new RenderResult(
            RenderFormat.Xlsx,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            content));
    }
}
