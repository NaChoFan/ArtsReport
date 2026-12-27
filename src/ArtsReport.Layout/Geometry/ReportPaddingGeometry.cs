using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>统一校验毫米留白与输出内容区域，避免各导出端分别猜测单位或叠加旧偏移。</summary>
public static class ReportPaddingGeometry
{
    /// <summary>校验四边及总和并生成独立副本；null保持旧模板路径。</summary>
    /// <param name="padding">源留白。</param>
    /// <returns>独立副本或null；非法毫米值抛出布局异常。</returns>
    public static ReportPadding? Copy(ReportPadding? padding)
    {
        if (padding is null) return null;
        Validate(padding); return padding.Clone();
    }

    /// <summary>从外轮廓扣除四边；留白挤满区域时返回零宽/高，不在边框外绘字。</summary>
    /// <param name="bounds">调用方坐标单位的外轮廓。</param>
    /// <param name="padding">毫米留白。</param>
    /// <param name="unitsPerMillimeter">调用方单位/毫米，如点为72/25.4。</param>
    /// <returns>与外轮廓同单位的内容区域。</returns>
    public static LayoutRectangle ContentBounds(LayoutRectangle bounds, ReportPadding padding, double unitsPerMillimeter)
    {
        ArgumentNullException.ThrowIfNull(padding); Validate(padding);
        if (!double.IsFinite(unitsPerMillimeter) || unitsPerMillimeter <= 0) throw new ReportLayoutException("留白单位比例必须为正有限值。");
        double left = Math.Min(bounds.Right, bounds.Left + padding.Left * unitsPerMillimeter);
        double top = Math.Min(bounds.Bottom, bounds.Top + padding.Top * unitsPerMillimeter);
        return new(left, top, Math.Max(0, bounds.Width - (padding.Left + padding.Right) * unitsPerMillimeter),
            Math.Max(0, bounds.Height - (padding.Top + padding.Bottom) * unitsPerMillimeter));
    }

    private static void Validate(ReportPadding padding)
    {
        if (new[] { padding.Left, padding.Top, padding.Right, padding.Bottom, padding.Left + padding.Right, padding.Top + padding.Bottom }
            .Any(value => !double.IsFinite(value) || value < 0)) throw new ReportLayoutException("各边留白及总和必须为非负有限毫米数值。");
    }
}
