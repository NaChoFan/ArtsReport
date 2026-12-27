namespace ArtsReport.Core;

/// <summary>以毫米表示四边内留白，数据模型不依赖平台Padding类型。</summary>
public class ReportPadding
{
    /// <summary>获取或设置左侧毫米留白，必须是非负有限值。</summary>
    public double Left { get; set; }
    /// <summary>获取或设置顶部毫米留白，必须是非负有限值。</summary>
    public double Top { get; set; }
    /// <summary>获取或设置右侧毫米留白，必须是非负有限值。</summary>
    public double Right { get; set; }
    /// <summary>获取或设置底部毫米留白，必须是非负有限值。</summary>
    public double Bottom { get; set; }
    /// <summary>创建独立数值副本，供布局、剪贴板和编辑器隔离源模型。</summary>
    /// <returns>不共享可变状态的毫米留白副本。</returns>
    public ReportPadding Clone() => new() { Left = Left, Top = Top, Right = Right, Bottom = Bottom };
}
