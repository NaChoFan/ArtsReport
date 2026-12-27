namespace ArtsReport.Export.Common;

/// <summary>供打印宿主通过 RenderContext.FormatOptions 选择无展示间隔的原尺寸白底位图。</summary>
public sealed class PngPrintOptions
{
    /// <summary>按旧图片导出器的 96 DPI 规则截断纸张像素，组件仍共用统一坐标。</summary>
    public bool TruncatePaperPixels { get; init; }

    /// <summary>按原生 Web 模板为二维码保留四模块静区，并在 ShowText 时分配底部说明区域。</summary>
    public bool UseWebQrLayout { get; init; }
}
