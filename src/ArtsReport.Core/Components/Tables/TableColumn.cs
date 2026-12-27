namespace ArtsReport.Core;

/// <summary>
/// 表示表格中的一列，保存 FastReport 模板中的列标识和设计宽度。
/// </summary>
public sealed class TableColumn
{
    /// <summary>
    /// 获取或设置列名称；为空时由序列化器按列序号生成兼容名称。
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// 获取或设置列宽，单位为毫米；非正值表示由表格总宽度自动均分。
    /// </summary>
    public double Width { get; set; }

    /// <summary>获取或设置是否在分页前按已求值内容计算列宽；不改写设计宽度。</summary>
    public bool AutoSize { get; set; }

    /// <summary>获取或设置运行列宽下限，单位毫米，默认0。</summary>
    public double MinWidth { get; set; }

    /// <summary>获取或设置运行列宽上限，单位毫米；null不限制，0是明确零宽度上限。</summary>
    public double? MaxWidth { get; set; }

    /// <summary>获取或设置是否在本列之前生成新面板；当前面板首列不额外生成空页，需启用表格横向分页。</summary>
    public bool PageBreak { get; set; }

    /// <summary>获取或设置连续保留列数（包含本列）；0或1不成组，组内嵌套声明不扩大当前组。</summary>
    public int KeepColumns { get; set; }
}
