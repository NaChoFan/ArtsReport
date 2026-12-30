using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 表示一次报表带布局计划。
/// </summary>
internal sealed class BandLayoutPlan
{
    /// <summary>
    /// 获取本次计划对应的源报表带。由规划器明确指定，避免每条记录先构造一个空带及其标识。
    /// </summary>
    public required ReportBand Band { get; init; }

    /// <summary>
    /// 获取或设置当前数据行。
    /// </summary>
    public ReportDataRow? DataRow { get; set; }

    /// <summary>记录经过筛选、排序后的组内序号和本次数据带绝对序号，跨页与分栏不改变编号。</summary>
    internal (int Group, int Absolute) RowNumbers { get; set; }

    /// <summary>当前组结束后确认的原生双遍组头变量及其行数，不改报表定义和组尾累计器。</summary>
    internal (string Name, int Count)? HeaderCount { get; set; }

    /// <summary>没有绑定父行的虚拟带按次复用同一组独立数据明细。分页器逐次展开，避免预建行数乘以明细数的对象。</summary>
    internal IReadOnlyList<BandLayoutPlan>? VirtualDetails { get; set; }

    /// <summary>当前层级记录在所属栏位内的额外横向偏移，单位为毫米。模板和原数据行保持不变。</summary>
    internal double HierarchyIndent { get; init; }

    /// <summary>获取或设置子带或分组带继承上下文的根带。标题子带无数据行，仍保留标题归属。</summary>
    public ReportBand? RowOwnerBand { get; set; }

    /// <summary>判断当前计划是否属于只排一次的标题区域，使嵌套子带随标题一起切换与页眉的先后顺序。</summary>
    internal bool IsTitlePlan => (RowOwnerBand ?? Band).Kind == ReportBandKind.ReportTitle;

    /// <summary>获取记录所属的数据源名；虚拟父带的空源也原样继承，不能回退到继承带的另一数据源。</summary>
    public string? EffectiveDataSourceName => RowOwnerBand is null ? Band.DataSourceName : RowOwnerBand.DataSourceName;

    /// <summary>获取或设置当前分组尾表达式可使用的汇总数据行快照。</summary>
    public IReadOnlyList<ReportDataRow>? AggregateRows { get; set; }
    /// <summary>获取或设置 KeepTogether 分页检查需要预留的后续高度。</summary>
    public double KeepWithNextHeight { get; set; }

    /// <summary>获取或设置需要与当前 Band 尽量保持同页的后续主从计划；布局前按各自数据上下文测量实际高度。</summary>
    public IReadOnlyList<BandLayoutPlan>? KeepWithNextPlans { get; set; }

    /// <summary>获取或设置输出当前报表带前是否强制开始新页。</summary>
    public bool ForcePageBreakBefore { get; set; }

    /// <summary>获取或设置当前内容自然跨页后需要重复输出的活动分组头。</summary>
    public IReadOnlyList<ReportBand> RepeatGroupHeaders { get; set; } = [];

    /// <summary>获取或设置从带重复根组头时借用的根记录计划；为空时沿用当前计划上下文，不改变正文记录。</summary>
    public BandLayoutPlan? RepeatGroupHeaderContext { get; set; }

    /// <summary>获取或设置当前记录所在的零基分栏索引。</summary>
    public int ColumnIndex { get; set; }

    /// <summary>获取或设置当前布局行的分栏数。</summary>
    public int ColumnCount { get; set; } = 1;

    /// <summary>获取或设置模板声明的单栏宽度；0 表示自动均分。</summary>
    public double ColumnWidth { get; set; }

    /// <summary>获取或设置页面各栏相对正文左边界的毫米偏移。数据带独立分栏时沿用默认的等距位置。</summary>
    public IReadOnlyList<double>? ColumnPositions { get; set; }

    /// <summary>获取或设置当前 DataBand 的分栏填充方向。</summary>
    public DataBandColumnLayout ColumnLayout { get; set; }

    /// <summary>获取或设置当前记录是否结束本行分栏。</summary>
    public bool IsColumnRowEnd { get; set; } = true;

    /// <summary>获取或设置当前记录是否为连续分栏 DataBand 的最后一条记录。</summary>
    public bool IsColumnSequenceEnd { get; set; } = true;

    /// <summary>获取或设置拥有当前列块的顶级 DataBand；从带计划也指向同一个主带。</summary>
    public ReportBand? ColumnOwnerBand { get; set; }

    /// <summary>获取或设置当前计划是否为一个主从列块的首个 Band。</summary>
    public bool IsColumnBlockStart { get; set; }

    /// <summary>获取或设置当前计划是否为一个主从列块的最后一个 Band。</summary>
    public bool IsColumnBlockEnd { get; set; }

    /// <summary>获取或设置列块按模板 Band 高度估算的总高度；动态测量不可用时作为预分页回退值。</summary>
    public double ColumnBlockEstimatedHeight { get; set; }

    /// <summary>获取或设置当前列块的完整计划集合；仅块首计划持有，用于按各数据行上下文测量动态高度。</summary>
    public IReadOnlyList<BandLayoutPlan>? ColumnBlockPlans { get; set; }
}
