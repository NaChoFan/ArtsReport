namespace ArtsReport.Core;

/// <summary>Matrix一种模板行角色的毫米行高与单元格外观，单元格文本/表达式/跨度不替代动态内容。</summary>
public sealed class MatrixRowAppearance
{
    /// <summary>获取或设置本角色自动行高覆盖；null继承Matrix.AutoSize，false保留手工行高。</summary>
    public bool? AutoSize { get; set; }
    /// <summary>获取或设置最小行高，单位毫米；零不限，不得大于有效最大行高。</summary>
    public double MinHeight { get; set; }
    /// <summary>获取或设置最大行高，单位毫米；零不限，过高内容按最终行高裁剪。</summary>
    public double MaxHeight { get; set; }
    /// <summary>获取或设置手工行高，单位毫米；零使用8毫米基线，开启自动行高时由内容与上下限替代。</summary>
    public double Height { get; set; }
    /// <summary>获取或设置每个行维度标题位置的外观。</summary>
    public List<TableCell> RowHeaders { get; set; } = [];
    /// <summary>获取或设置动态明细位置的外观。</summary>
    public TableCell Detail { get; set; } = new();
    /// <summary>获取或设置各层列小计位置的外观，索引是父级层号。</summary>
    public List<TableCell> Subtotals { get; set; } = [];
    /// <summary>获取或设置行总计位置的外观。</summary>
    public TableCell? Total { get; set; }
}
