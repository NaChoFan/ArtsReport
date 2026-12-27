using ArtsReport.Designer.WebAssembly.Services;
using Microsoft.JSInterop;
using ArtsReport.Export.Common.Images;
using ArtsReport.Export.Common;
using ArtsReport.Rendering;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private readonly Dictionary<RenderFormat, string> _additionalDownloads = [];
    private readonly IJSRuntime? _browserRuntime;

    /// <summary>在浏览器宿主中使用同一 HTML 渲染器和本地 Canvas，不依赖桌面原生图形库。</summary>
    /// <param name="textMeasurer">已经注册的浏览器文字测量服务。</param>
    /// <param name="browserRuntime">当前设计器的 JavaScript 运行时，不用于远程服务调用。</param>
    internal DesignerState(Layout.IReportTextMeasurer textMeasurer, IJSRuntime browserRuntime) : this(textMeasurer)
    {
        _browserRuntime = browserRuntime;
        _pngExporter = new BrowserRasterExporter(_htmlRenderer, browserRuntime, RenderFormat.Png);
        _pdfExporter = new BrowserRasterExporter(_htmlRenderer, browserRuntime, RenderFormat.Pdf);
    }

    /// <summary>获取当前编辑版本成功生成的扩展文件下载地址。编辑或切换模板后清除全部地址。</summary>
    internal IReadOnlyDictionary<RenderFormat, string> AdditionalDownloads => _additionalDownloads;

    /// <summary>使用现有预览数据与生成版本检查导出指定文件，开始重试前仅移除该格式的上次结果。</summary>
    /// <param name="format">工具栏中选择的扩展格式。</param>
    /// <returns>生成成功的下载地址。模板校验失败或编辑快照过期时返回空字符串。</returns>
    internal Task<string> ExportAdditionalDataUrlAsync(RenderFormat format)
    {
        var renderer = ExtendedReportFormats.Create(format);
        if (renderer is RasterReportExporter && _browserRuntime is not null)
            renderer = new BrowserRasterExporter(_htmlRenderer, _browserRuntime, format);
        return ExportAdditionalFormatAsync(renderer, format, format.ToString().ToUpperInvariant(), value =>
        {
            if (value.Length == 0) _additionalDownloads.Remove(format);
            else _additionalDownloads[format] = value;
        });
    }
}
