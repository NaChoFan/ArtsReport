using System.Text;
using ArtsReport.Export.Common;
using ArtsReport.Export.Common.Images;
using ArtsReport.Rendering;
using ArtsReport.Export.Pdf;
using ArtsReport.Layout;
using Microsoft.JSInterop;

namespace ArtsReport.Designer.WebAssembly.Services;

/// <summary>在 WASM 设计器内用本地 Canvas 绘制统一布局。浏览器不加载系统 Skia 动态库或上传报表。</summary>
internal sealed class BrowserRasterExporter : IReportRenderer
{
    private readonly HtmlReportRenderer _html;
    private readonly IJSRuntime _runtime;
    private readonly string _mime;

    /// <summary>为当前命令绑定目标编码和设计器内的渲染服务。</summary>
    /// <param name="html">已有 HTML 渲染器，沿用本次导出用途和组件筛选。</param>
    /// <param name="runtime">设计器本地 JavaScript 运行时。</param>
    /// <param name="format">工具栏选中的栅格或纸面编码。</param>
    /// <exception cref="ArgumentOutOfRangeException">传入非位图格式。</exception>
    internal BrowserRasterExporter(HtmlReportRenderer html, IJSRuntime runtime, RenderFormat format)
    {
        _html = html;
        _runtime = runtime;
        Format = format;
        _mime = format switch
        {
            RenderFormat.Pdf => "application/pdf",
            RenderFormat.Png => "image/png",
            RenderFormat.Jpeg => "image/jpeg",
            RenderFormat.WebP => "image/webp",
            _ when RasterImageEncoder.UsesRawPixels(format) => RasterImageEncoder.MediaType(format),
            _ => throw new ArgumentOutOfRangeException(nameof(format), "浏览器不支持指定的位图格式。"),
        };
    }

    /// <summary>获取本次浏览器绘制的目标文件格式。</summary>
    public RenderFormat Format { get; }

    /// <summary>先核算图像尺寸，按页绘制允许导出的内容。BMP 和 TIFF 复用本机端的 24 位文件写入逻辑。</summary>
    /// <param name="context">已准备的本次布局，包含输出用途与标题。</param>
    /// <param name="cancellationToken">开始渲染、等待浏览器和编码时的取消令牌。</param>
    /// <returns>可供本地下载的完整图像。</returns>
    /// <exception cref="ReportRenderingException">浏览器不支持目标编码、渲染失败或像素数据不完整。</exception>
    /// <exception cref="OperationCanceledException">用户取消了本次渲染。</exception>
    public async Task<RenderResult> RenderAsync(RenderContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool pdf = Format == RenderFormat.Pdf;
        var size = PngReportExporter.MeasureRaster(context.LayoutDocument.Pages, pdf ? RenderFormat.Png : Format, null);
        var labels = Format == RenderFormat.Zpl && context.FormatOptions is ZplExportOptions { EnableRfidEncoding: true }
            ? ZplRfidWriter.Collect(context, Format, context.LayoutDocument.ForOutput(context.Purpose, cancellationToken).Pages, cancellationToken)
            : null;
        var html = await _html.RenderAsync(context, cancellationToken);
        bool raw = pdf || RasterImageEncoder.UsesRawPixels(Format);
        byte[] content;
        try
        {
            object?[] arguments = [Encoding.UTF8.GetString(html.Content), raw ? "rgba" : Format.ToString().ToLowerInvariant(),
                size.Width, size.Height, size.PaperSizes];
            var pages = context.LayoutDocument.Pages;
            if (pages.Any(page => page.ContinuationTop.HasValue))
            {
                // CSS 坐标仅保留三位小数。按布局的完整精度向下一个像素取整，禁止半透明边缘越过起印线。
                int[] starts = pages.Select(page => checked((int)Math.Ceiling(
                    LayoutUnitConverter.MillimetersToPixels(page.ContinuationTop ?? 0)))).ToArray();
                arguments = [.. arguments, starts];
            }
            content = await _runtime.InvokeAsync<byte[]>("artsReportRaster.export", cancellationToken, arguments);
        }
        catch (JSException error)
        {
            throw new ReportRenderingException($"浏览器绘制失败，{error.Message.Split('\n')[0]}");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (content.Length == 0) throw new ReportRenderingException("浏览器未返回有效图像。");
        if (!raw) return new(Format, _mime, content);

        int stride = checked(size.Width * 4);
        if (content.Length != checked(stride * size.Height)) throw new ReportRenderingException("浏览器返回的像素数量与页面尺寸不一致。");
        // 由浏览器完成字形、路径和图像绘制，签名域仍按准备页物理坐标独立写入。
        if (pdf) return new(Format, _mime, PdfRasterDocumentWriter.Write(context, content, cancellationToken));
        return new(Format, _mime, RasterImageEncoder.EncodeRaw(Format, size, y => content.AsMemory(y * stride, stride),
            rgba: true, cancellationToken, labels));
    }
}
