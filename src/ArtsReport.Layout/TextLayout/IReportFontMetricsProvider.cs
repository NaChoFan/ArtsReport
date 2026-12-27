namespace ArtsReport.Layout;

/// <summary>真实字体测量的可选垂直能力，不要求既有只测宽度的宿主实现新方法。</summary>
public interface IReportFontMetricsProvider : IReportTextMeasurer
{
    /// <summary>测量最终字体/字号/粗斜体的上升、下降及推荐行间留白；不重新求值文本或依赖模板几何。</summary>
    /// <param name="style">已解析的最终字体样式。</param>
    /// <returns>非负有限毫米指标，其总和必须大于零。</returns>
    ReportFontMetrics MeasureFontMetrics(LayoutComponent style);
}
