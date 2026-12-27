namespace ArtsReport.Export.Common;

/// <summary>富文本绘制上下文的本次单位与宽度，不写回源模板。</summary>
internal sealed class SkiaRichTextOptions
{
    /// <summary>一磅对应的输出单位，PDF为1、PNG为96/72。</summary>
    internal float UnitsPerPoint { get; init; } = 1;
    /// <summary>内容可用宽度；正无穷表示不限制，零宽内容由外层裁剪，不强行拆空行。</summary>
    internal float MaximumWidth { get; init; } = float.PositiveInfinity;
    /// <summary>是否保留既有解析器支持的内嵌图片位置标记。</summary>
    internal bool PicturesInParagraph { get; init; }
}
