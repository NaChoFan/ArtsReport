namespace ArtsReport.Core;

/// <summary>
/// 表示报表运行上下文，承载参数、当前数据行和数据表集合。
/// </summary>
public sealed class ReportExecutionContext
{
    /// <summary>本次数据带文字排序的宿主区域规则。留空时使用当前文化，数字和日期始终按原有类型比较。</summary>
    public Comparison<string>? BandTextComparison { get; set; }

    private readonly Dictionary<string, ReportDataTable> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, object?> _totals = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>当前分组及页级汇总的只读视图，供独立脚本进程逐次复制实际生效的名称和值。</summary>
    internal IReadOnlyDictionary<string, object?> TotalValues => _totals;

    /// <summary>当前双遍报表第一遍产生的书签物理页号，子报表与下一次执行不能继承该索引。</summary>
    internal IReadOnlyDictionary<string, int>? BookmarkPages { get; set; }

    /// <summary>仅在已识别的双遍组头中可读的计数，不加入正式累计器或宿主变量。</summary>
    internal (string Name, int Count)? HeaderCount { get; set; }

    /// <summary>当前可见数据带在最内层组和本次行集中的一基序号。非明细上下文为零。</summary>
    internal (int Group, int Absolute) RowNumbers { get; set; }

    /// <summary>本次排版明确声明的对话框输入成员，不允许借此读取任意类型成员。</summary>
    internal IReadOnlyDictionary<string, object?>? DialogValues { get; set; }

    /// <summary>当前对话框为数据带提供的附加筛选，子报表返回时恢复。</summary>
    internal Func<ReportBand, ReportDataRow, bool>? DialogFilter { get; set; }

    /// <summary>
    /// 获取或设置报表参数集合。
    /// </summary>
    public ReportParameterBag Parameters { get; set; } = new();

    /// <summary>
    /// 获取或设置当前数据行。
    /// </summary>
    public ReportDataRow? CurrentRow { get; set; }

    /// <summary>获取或设置本次报表执行的本地日期时间。默认取上下文创建时刻，供各行和多遍分页共享同一个 Date 系统变量。</summary>
    public DateTime ReportDate { get; set; } = DateTime.Now;

    /// <summary>获取或设置页脚和栏尾按数据源名称读取的本页末行。仅在生成尾带期间有效，不改变当前行和页级汇总范围。</summary>
    public IReadOnlyDictionary<string, ReportDataRow>? FooterRows { get; set; }

    /// <summary>获取或设置仅在Matrix正文条件求值期间存在的位置及聚合快照；调用结束后恢复外层快照。</summary>
    public MatrixCellExecutionContext? CurrentMatrixCell { get; set; }

    /// <summary>
    /// 获取或设置当前逻辑页码；分组启用 ResetPageNumber 后可重新从 1 开始。
    /// </summary>
    public int CurrentPageNumber { get; set; } = 1;

    /// <summary>
    /// 获取或设置当前报表布局文档中的绝对页码，该值不受分组页码重置影响。
    /// </summary>
    public int AbsolutePageNumber { get; set; } = 1;

    /// <summary>
    /// 获取或设置当前布局文档的物理总页数；包含总页数系统变量时由布局引擎通过稳定多遍分页计算。
    /// </summary>
    public int TotalPages { get; set; }

    /// <summary>
    /// 获取或设置当前是否处于双遍渲染的第一遍（用于脚本或表达式区分预统计阶段与最终输出阶段）。
    /// </summary>
    public bool IsFirstPass { get; set; }

    /// <summary>
    /// 获取或设置当前是否处于最终输出遍；单遍渲染及双遍渲染第二遍均为 true。
    /// </summary>
    public bool IsFinalPass { get; set; } = true;

    /// <summary>
    /// 获取或设置当前分组汇总范围中的数据行。仅在布局分组尾时赋值，其他位置为空。
    /// </summary>
    public IReadOnlyList<ReportDataRow>? CurrentGroupRows { get; set; }    /// <summary>
    /// 获取或设置当前数据行所属的数据源名称；关系字段导航依赖该名称确定起点。
    /// </summary>
    public string? CurrentDataSourceName { get; set; }

    /// <summary>
    /// 获取或设置关联主表字段解析函数。参数依次为当前数据源、当前行和不含 Fields 前缀的关系路径。
    /// </summary>
    public Func<string, ReportDataRow, string, object?>? ResolveRelatedFieldValue { get; set; }

    /// <summary>
    /// 读取当前行字段；字段路径包含点号且当前行没有同名字段时，交给关系导航解析器处理。
    /// </summary>
    /// <param name="fieldPath">字段名称或关联父表路径，例如 Name 或 Categories.CategoryName。</param>
    /// <returns>字段值；没有当前行、字段或匹配关系时返回空。</returns>
    public object? GetCurrentFieldValue(string fieldPath)
    {
        if (CurrentRow is null || string.IsNullOrWhiteSpace(fieldPath)) return null;
        string normalizedPath = fieldPath.Trim();
        if (CurrentRow.TryGet(normalizedPath, out object? directValue)) return directValue;
        return normalizedPath.Contains('.', StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(CurrentDataSourceName) &&
            ResolveRelatedFieldValue is not null
                ? ResolveRelatedFieldValue(CurrentDataSourceName, CurrentRow, normalizedPath)
                : null;
    }


    /// <summary>
    /// 获取数据表集合。
    /// </summary>
    public IReadOnlyCollection<ReportDataTable> Tables => _tables.Values;

    /// <summary>
    /// 设置数据表。
    /// </summary>
    /// <param name="table">数据表。</param>
    public void SetTable(ReportDataTable table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table.Name);
        _tables[table.Name] = table;
    }

    /// <summary>
    /// 设置指定运行汇总名称的当前值。
    /// </summary>
    /// <param name="name">汇总名称。</param>
    /// <param name="value">当前汇总结果。</param>
    public void SetTotalValue(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _totals[name] = value;
    }

    /// <summary>
    /// 尝试获取指定运行汇总名称的当前值。
    /// </summary>
    /// <param name="name">汇总名称。</param>
    /// <param name="value">汇总结果。</param>
    /// <returns>存在该汇总定义时返回 true；否则返回 false。</returns>
    public bool TryGetTotalValue(string name, out object? value)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            value = null;
            return false;
        }

        if (HeaderCount is { } header && name.Trim() == header.Name)
        {
            value = IsFinalPass ? header.Count : 0;
            return true;
        }
        return _totals.TryGetValue(name.Trim(), out value);
    }

    /// <summary>
    /// 获取指定运行汇总名称的当前值；未找到时返回 null。
    /// </summary>
    /// <param name="name">汇总名称。</param>
    /// <returns>汇总结果或 null。</returns>
    public object? GetTotalValue(string name)
    {
        return TryGetTotalValue(name, out object? value) ? value : null;
    }

    /// <summary>
    /// 清空运行时汇总结果字典。
    /// </summary>
    public void ClearTotals()
    {
        _totals.Clear();
    }

    /// <summary>
    /// 尝试获取数据表。
    /// </summary>
    /// <param name="name">数据表名称。</param>
    /// <param name="table">数据表。</param>
    /// <returns>找到数据表时返回 true；否则返回 false。</returns>
    public bool TryGetTable(string name, out ReportDataTable? table)
    {
        return _tables.TryGetValue(name, out table);
    }
}
