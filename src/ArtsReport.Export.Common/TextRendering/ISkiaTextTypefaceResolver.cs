using SkiaSharp;

namespace ArtsReport.Export.Common;

/// <summary>一次文档绘制的字体收集/替代入口；返回字体由文档会话拥有，不改变原文字或测量结果。</summary>
internal interface ISkiaTextTypefaceResolver
{
    /// <summary>收集时不向画布输出文字，其他布局测量仍走原路径。</summary>
    bool IsCollecting { get; }
    /// <summary>记录实际文字/整形字形，或返回可借用的替代字体；null表示保持原字体。</summary>
    SKTypeface? Resolve(SKTypeface original, string text, uint[] glyphs);
    /// <summary>某段实际整形不等价时整份文档停用该字体子集；已有字体资源仍由会话保留到文档关闭。</summary>
    void Reject(SKTypeface original);
}
