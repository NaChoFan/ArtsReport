using ArtsReport.Imaging;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common.Images;

/// <summary>生成连续位图、独立纸面和打印绘图文件。与 PNG 共用一次绘制和统一的像素预算。</summary>
public sealed class RasterReportExporter : IReportRenderer
{
    /// <summary>选择一种固定的位图编码，实例可跨报表复用。</summary>
    /// <param name="format">扩展清单中的栅格或纸面格式。PNG 沿用原有导出器和打印选项。</param>
    /// <exception cref="ArgumentOutOfRangeException">所选格式不属于该导出器。</exception>
    public RasterReportExporter(RenderFormat format)
    {
        if (format is not (RenderFormat.Jpeg or RenderFormat.WebP) && !RasterImageEncoder.UsesRawPixels(format))
            throw new ArgumentOutOfRangeException(nameof(format), "不支持该栅格输出格式。");
        Format = format;
    }

    /// <summary>获取本实例固定的文件格式。渲染上下文中的格式不能改变已选编码。</summary>
    public RenderFormat Format { get; }

    /// <summary>渲染已分页内容，以 96 DPI 绘制，采用白色纸张背景。</summary>
    /// <param name="context">单次请求的布局、用途和元数据。</param>
    /// <param name="cancellationToken">绘制及编码期间的取消令牌。</param>
    /// <returns>匹配所选格式的媒体类型和文件字节。</returns>
    /// <exception cref="OperationCanceledException">操作已取消。</exception>
    /// <exception cref="ReportRenderingException">像素超限或当前平台的编码器不可用。</exception>
    public Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        NativeGraphicsRuntime.EnsureWindowsLibraries();
        return PngReportExporter.RenderRasterAsync(context, Format, cancellationToken);
    }
}
