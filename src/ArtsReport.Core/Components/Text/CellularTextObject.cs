namespace ArtsReport.Core;

/// <summary>
/// 表示逐字符分格绘制的文本组件，常用于金融票据、证件号码和固定格式表单。
/// </summary>
public sealed class CellularTextObject : TextObject
{
    /// <summary>获取或设置每个字格的边框线型，独立于组件外框。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ReportBorderStyle CellBorderStyle { get; set; }

    /// <summary>获取或设置单格宽度，单位为毫米；零表示根据最终字体自动计算。</summary>
    public double CellWidth { get; set; }

    /// <summary>获取或设置单格高度，单位为毫米；零表示根据最终字体自动计算。</summary>
    public double CellHeight { get; set; }

    /// <summary>获取或设置相邻单格的水平间距，单位为毫米。</summary>
    public double HorizontalSpacing { get; set; }

    /// <summary>获取或设置相邻单格的垂直间距，单位为毫米。</summary>
    public double VerticalSpacing { get; set; }
}
