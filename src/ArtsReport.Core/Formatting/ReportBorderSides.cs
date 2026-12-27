namespace ArtsReport.Core;

/// <summary>四边覆盖集合；空边/空字段继续使用统一边框，不自行开启被BorderLines关闭的边。</summary>
public sealed class ReportBorderSides
{
    /// <summary>获取或设置左边覆盖。</summary>
    public ReportBorderSide? Left { get; set; }
    /// <summary>获取或设置上边覆盖。</summary>
    public ReportBorderSide? Top { get; set; }
    /// <summary>获取或设置右边覆盖。</summary>
    public ReportBorderSide? Right { get; set; }
    /// <summary>获取或设置下边覆盖。</summary>
    public ReportBorderSide? Bottom { get; set; }
    /// <summary>按单一边线读取覆盖；组合标志不是一条边。</summary>
    /// <param name="line">Left/Top/Right/Bottom之一。</param>
    /// <returns>对应覆盖或null。</returns>
    public ReportBorderSide? GetSide(ReportBorderLines line) => line switch
    {
        ReportBorderLines.Left => Left, ReportBorderLines.Top => Top, ReportBorderLines.Right => Right, ReportBorderLines.Bottom => Bottom,
        _ => throw new ArgumentOutOfRangeException(nameof(line), "必须指定单一边线。"),
    };
    /// <summary>深拷贝四边，防止条件样式和分页副本修改源模板。</summary>
    public ReportBorderSides Clone() => new() { Left = Left?.Clone(), Top = Top?.Clone(), Right = Right?.Clone(), Bottom = Bottom?.Clone() };
    /// <summary>返回第一个无效边线声明说明；全部合法时返回null，不表示该样式已有绘制实现。</summary>
    public string? GetValidationError() => new[] { Left, Top, Right, Bottom }.Select(side => side?.GetValidationError()).FirstOrDefault(error => error is not null);
}
