namespace ArtsReport.Export.Common;

/// <summary>共同基线上的推荐字体包络；单位由调用方字号决定，供字体段及富文本样式段共用。</summary>
internal struct SkiaFontEnvelope
{
    /// <summary>基线上方最小负坐标。</summary>
    internal float Ascent { get; private set; }
    /// <summary>基线下方最大非负距离。</summary>
    internal float Descent { get; private set; }
    /// <summary>最大非负推荐行间留白。</summary>
    internal float Leading { get; private set; }
    /// <summary>共同基线推荐框总高。</summary>
    internal readonly float Height => -Ascent + Descent + Leading;

    /// <summary>分别合并三项极值；最大总行距不一定覆盖另一个字体的上升或下降。</summary>
    internal void Include(float ascent, float descent, float leading)
    { Ascent = Math.Min(Ascent, ascent); Descent = Math.Max(Descent, descent); Leading = Math.Max(Leading, leading); }

    /// <summary>极少数字体指标不足一个字号时，把不足量作为推荐留白，保持指标与行框总高相同。</summary>
    internal void EnsureMinimumHeight(float size) => Leading = Math.Max(Leading, size - (-Ascent + Descent));
}
