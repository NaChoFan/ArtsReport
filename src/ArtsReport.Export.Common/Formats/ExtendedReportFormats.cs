using ArtsReport.Export.Common.Data;
using ArtsReport.Export.Common.Images;
using ArtsReport.Export.Common.Json;
using ArtsReport.Export.Common.Presentation;
using ArtsReport.Rendering;

namespace ArtsReport.Export.Common;

/// <summary>在服务、设计器和 SDK 间共享扩展下载清单。路由只注册已明确声明的格式。</summary>
public static class ExtendedReportFormats
{
    /// <summary>返回不改变既有独立导出入口的只读格式列表。顺序与追加的枚举值一致。</summary>
    public static IReadOnlyList<RenderFormat> Formats { get; } = Array.AsReadOnly(new[]
    {
        RenderFormat.Json, RenderFormat.Jpeg, RenderFormat.WebP, RenderFormat.Bmp, RenderFormat.Tiff,
        RenderFormat.Pptx, RenderFormat.Odp, RenderFormat.Xps, RenderFormat.Ps, RenderFormat.Tex,
        RenderFormat.Dbf, RenderFormat.Xaml, RenderFormat.Mht, RenderFormat.Gif, RenderFormat.Emf,
        RenderFormat.Zpl, RenderFormat.Txt, RenderFormat.Ppml, RenderFormat.Dxf, RenderFormat.Hpgl,
    });

    /// <summary>按文件类型创建独立的无状态导出器，使用调用时传入的报表快照。</summary>
    /// <param name="format">扩展下载清单中列出的格式。</param>
    /// <returns>与格式绑定的渲染器。依赖浏览器画布的宿主可独立适配位图来源。</returns>
    /// <exception cref="ArgumentOutOfRangeException">传入未注册的格式。</exception>
    public static IReportRenderer Create(RenderFormat format) => format switch
    {
        RenderFormat.Json => new JsonReportExporter(),
        RenderFormat.Pptx or RenderFormat.Odp => new PresentationReportExporter(format),
        RenderFormat.Tex or RenderFormat.Dbf or RenderFormat.Txt or RenderFormat.Mht => new DocumentDataExporter(format),
        _ when Formats.Contains(format) => new RasterReportExporter(format),
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
}
