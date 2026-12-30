namespace ArtsReport.Core;

/// <summary>
/// 表示报表中的子报表占位组件，用于绑定外部模板或报表片段。
/// </summary>
public sealed class SubreportObject : ReportComponent
{
    /// <summary>
    /// 获取或设置同一报表内被引用的页面名称，对应 FastReport SubreportObject.ReportPage。
    /// </summary>
    public string? ReportPageName { get; set; }

    /// <summary>获取或设置内部页是否随当前父行打印。开启时通过已声明的主从关系限制子页数据，未开启的历史独立子页仍保留全表语义。</summary>
    public bool PrintOnParent { get; set; }

    /// <summary>
    /// 获取或设置子报表模板路径、资源名或标识。
    /// </summary>
    public string TemplateReference { get; set; } = "subreport.artsreport.json";

    /// <summary>
    /// 获取或设置传递给子报表的数据源名称。
    /// </summary>
    public string? DataSourceName { get; set; }

    /// <summary>
    /// 获取或设置内联子报表定义。为空时运行时只使用模板引用并输出诊断信息。
    /// </summary>
    public ReportDocument? InlineReport { get; set; }
}
