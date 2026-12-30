namespace ArtsReport.Core;

/// <summary>
/// 表示一个完整的报表文档，是模板加载、布局、渲染和打印的根对象。
/// </summary>
public sealed class ReportDocument
{
    private int _maxPages;
    private string? _defaultPrinterName;

    /// <summary>获取或设置最大准备物理页数；零不限制，负数拒绝。持久化到模板，不限制数据读取量或裁切既有准备结果。</summary>
    public int MaxPages
    {
        get => _maxPages;
        set { if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), value, "最大页数不能小于零。"); _maxPages = value; }
    }

    /// <summary>
    /// 获取或设置模板结构版本。
    /// </summary>
    public string SchemaVersion { get; set; } = ReportTemplateVersions.Current;

    /// <summary>
    /// 获取或设置报表名称。
    /// </summary>
    public string Name { get; set; } = "未命名报表";

    /// <summary>获取或设置报表作者，对应 FastReport ReportInfo.Author 和输出文档作者。</summary>
    public string? Author { get; set; }

    /// <summary>获取或设置报表说明，对应 FastReport ReportInfo.Description 和输出文档主题。</summary>
    public string? Description { get; set; }

    /// <summary>获取或设置用于文档检索的逗号分隔关键字。</summary>
    public string? Keywords { get; set; }

    /// <summary>获取或设置创建模板的应用程序名称。</summary>
    public string? Creator { get; set; }

    /// <summary>获取或设置逐行排列的副本名称。首行为预览名称，后续行按打印份数依次使用，超出时沿用最后一行。空值表示不区分副本。</summary>
    public string? PrintCopyNames { get; set; }

    /// <summary>获取或设置模板的默认打印队列。单次打印指定的队列优先，空白表示模板不指定队列。</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultPrinterName
    {
        get => _defaultPrinterName;
        set => _defaultPrinterName = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    /// 获取或设置报表页面集合。
    /// </summary>
    public List<ReportPage> Pages { get; set; } = [];

    /// <summary>运行前的声明式输入页，独立于参与分页的纸面页面，不包含用户临时输入。</summary>
    public List<ReportDialogElement> Dialogs { get; set; } = [];

    /// <summary>
    /// 获取或设置报表参数集合。
    /// </summary>
    public List<ReportParameter> Parameters { get; set; } = [];

    /// <summary>获取或设置模板声明的数据连接集合。</summary>
    public List<ReportDataConnection> DataConnections { get; set; } = [];
    /// <summary>获取或设置数据源之间的关系集合。</summary>
    public List<ReportDataRelation> DataRelations { get; set; } = [];
    /// <summary>
    /// 获取或设置报表数据源集合。
    /// </summary>
    public List<ReportDataSource> DataSources { get; set; } = [];

    /// <summary>
    /// 获取或设置报表样式集合。
    /// </summary>
    public List<ReportStyle> Styles { get; set; } = [];

    /// <summary>
    /// 获取或设置声明式运行汇总定义集合，对应 FastReport Dictionary.Totals。
    /// </summary>
    public List<ReportTotal> Totals { get; set; } = [];

    /// <summary>
    /// 获取或设置是否启用通用双遍渲染（DoublePass）；启用后第一遍收集总页数与汇总状态，最终遍输出成品。
    /// </summary>
    public bool DoublePass { get; set; }

    /// <summary>
    /// 获取或设置报表级 C# 脚本代码，设计器负责维护，宿主按安全策略决定是否执行。
    /// </summary>
    public string ScriptCode { get; set; } = string.Empty;

    /// <summary>获取或设置开始时调用的同步C#方法名，签名为void(object, EventArgs)；空白表示无命名处理器。</summary>
    public string StartReportEvent { get; set; } = string.Empty;

    /// <summary>获取或设置结束清理时调用的同步C#方法名，需宿主明确授权；空白表示无命名处理器。</summary>
    public string FinishReportEvent { get; set; } = string.Empty;

    /// <summary>获取或设置C#脚本附加程序集名称/路径声明；只保存元数据，加载模板或普通Prepare不会加载程序集。</summary>
    public List<string> ReferencedAssemblies { get; set; } = [];

    /// <summary>
    /// 根据名称查找报表参数。找不到时返回空。
    /// </summary>
    /// <param name="name">参数名称。</param>
    /// <returns>匹配的报表参数；找不到时返回空。</returns>
    public ReportParameter? FindParameter(string name)
    {
        return ReportParameterTree.Find(Parameters, name);
    }

    /// <summary>
    /// 根据名称查找报表数据源。找不到时返回空。
    /// </summary>
    /// <param name="name">数据源名称。</param>
    /// <returns>匹配的报表数据源；找不到时返回空。</returns>
    public ReportDataSource? FindDataSource(string name)
    {
        return DataSources.FirstOrDefault(dataSource => string.Equals(dataSource.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 解析子报表的内联文档或同一 FRX 中的目标页面，并共享当前报表的数据、参数和样式定义。
    /// </summary>
    /// <param name="subreport">需要解析的子报表组件。</param>
    /// <returns>可供布局器展开的报表视图；找不到目标页面时返回空。</returns>
    public ReportDocument? ResolveSubreport(SubreportObject subreport)
    {
        ArgumentNullException.ThrowIfNull(subreport);
        if (subreport.InlineReport is not null) return subreport.InlineReport;
        if (string.IsNullOrWhiteSpace(subreport.ReportPageName)) return null;
        ReportPage? page = Pages.FirstOrDefault(item => string.Equals(item.Name, subreport.ReportPageName, StringComparison.OrdinalIgnoreCase));
        if (page is null) return null;
        return new ReportDocument
        {
            SchemaVersion = SchemaVersion,
            Name = $"{Name}/{page.Name}",
            Author = Author,
            Description = Description,
            Keywords = Keywords,
            Creator = Creator,
            PrintCopyNames = PrintCopyNames,
            DefaultPrinterName = DefaultPrinterName,
            Pages = [page],
            Parameters = Parameters,
            DataConnections = DataConnections,
            DataRelations = DataRelations,
            DataSources = DataSources,
            Styles = Styles,
            Totals = Totals,
            DoublePass = DoublePass,
            ScriptCode = ScriptCode,
            StartReportEvent = StartReportEvent,
            FinishReportEvent = FinishReportEvent,
            ReferencedAssemblies = ReferencedAssemblies,
        };
    }
}
