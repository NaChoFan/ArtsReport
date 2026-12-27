namespace ArtsReport.Layout;

/// <summary>按本行实际文字测量字体回退后的垂直包络；既有只测主字体的实现无需改变。</summary>
public interface IReportTextFontMetricsProvider : IReportFontMetricsProvider
{
    /// <summary>测量已经求值且完成折行的一行文字，合并实际字体的最大上升、下降及推荐留白。</summary>
    /// <param name="text">一行显示文字；空行使用主字体指标，不重新求值表达式。</param>
    /// <param name="style">已经解析单格覆盖的最终字体样式。</param>
    /// <returns>非负有限毫米指标，总和必须大于零。</returns>
    ReportFontMetrics MeasureFontMetrics(string text, LayoutComponent style);
}
