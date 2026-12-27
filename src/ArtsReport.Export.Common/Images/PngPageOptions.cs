using ArtsReport.Layout;

namespace ArtsReport.Export.Common;

/// <summary>以指定物理分辨率输出无展示间隔的 PNG 纸面，沿用调用方的输出用途筛选组件。</summary>
public sealed class PngPageOptions
{
    /// <summary>水平和垂直方向每英寸像素数，必须大于零。画布仍受统一像素预算约束。</summary>
    public int Resolution { get; init; } = (int)LayoutUnitConverter.DefaultDpi;

    /// <summary>旧桌面分图导出按每毫米 3.78 个设计单位计算画布并截去小数像素。默认按物理尺寸向上取整。</summary>
    public bool UseLegacyPaperPixels { get; init; }
}
