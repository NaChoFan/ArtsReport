namespace ArtsReport.Layout;

/// <summary>由宿主提供的整行字体测量策略；布局不依赖平台字体库，测量单位统一为毫米。</summary>
public interface IReportTextMeasurer
{
    /// <summary>测量不含换行的完整字符串，消费最终字号、字体及粗斜体；不得把字偶距简单替换为字符宽度相加。</summary>
    /// <param name="text">待测量的一行文字，可为空。</param>
    /// <param name="style">已应用命名样式、内联样式和条件样式的组件。</param>
    /// <returns>非负有限毫米宽度；宿主测量失败应抛出异常而非返回猜测值。</returns>
    double MeasureWidth(string text, LayoutComponent style);
}
