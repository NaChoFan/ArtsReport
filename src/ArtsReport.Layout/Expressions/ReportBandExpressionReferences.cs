using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>按布局引擎的受限过滤/排序语法发现字段引用，不解析C#、不求值参数或访问业务数据。</summary>
public static class ReportBandExpressionReferences
{
    /// <summary>沿唯一有效的Child父链发现继承记录的DataBand；不取数、不执行分页计划，不按子带自身源名猜测。</summary>
    /// <param name="page">子带所在实际页面。</param>
    /// <param name="child">必须属于该页的实际Child对象。</param>
    /// <returns>可确定的DataBand原引用；孤儿、循环、父名称歧义或不支持父类型返回空。虚拟DataBand也可返回，其源名仍可能为空。</returns>
    public static ReportBand? GetChildRowOwner(ReportPage page, ReportBand child)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(child);
        if (child.Kind != ReportBandKind.Child || !page.Bands.Any(item => ReferenceEquals(item, child))) return null;
        HashSet<ReportBand> visited = [];
        ReportBand current = child;
        while (current.Kind == ReportBandKind.Child)
        {
            if (!visited.Add(current)) return null;
            var parents = page.Bands.Where(parent => IsChildOf(current, parent)).Take(2).ToArray();
            if (parents.Length != 1) return null;
            current = parents[0];
        }
        return current.Kind == ReportBandKind.Data ? current : null;
    }

    /// <summary>元数据发现与正式计划共用父名匹配政策，不裁剪名称或按显示别名匹配。</summary>
    internal static bool IsChildOf(ReportBand child, ReportBand parent) => child.Kind == ReportBandKind.Child
        && string.Equals(child.ParentBandName, parent.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>读取分组键的实际字段路径，规则与布局相同；不是通用表达式或参数求值。</summary>
    /// <param name="expression">组头GroupExpression，空白返回空字符串。</param>
    /// <returns>去除Fields前缀/外围方括号的字段路径，复杂正文保留供调用方提示未验证。</returns>
    public static string GetGroupFieldPath(string? expression) => GetGroupFieldPath(expression, null);

    /// <summary>在指定根数据带的上下文中识别分组键，与实际分组取值共用路径规则。</summary>
    /// <param name="expression">组头的分组表达式。</param>
    /// <param name="dataSourceName">本次参与分组的根数据源内部名，可为空。</param>
    /// <returns>剥离当前源名或 Fields 后的相对字段路径，未设置分组时返回空字符串。</returns>
    public static string GetGroupFieldPath(string? expression, string? dataSourceName) =>
        string.IsNullOrWhiteSpace(expression) ? string.Empty : BandRowProcessor.NormalizeField(expression, dataSourceName);

    /// <summary>获取本页可能参与分组取键的有名源根数据带；组头自身源名不限定这些根带，嵌套明细和虚拟无源根不参与。</summary>
    /// <param name="page">当前页面；仅读取元数据，不取数或承诺运行时一定有行。</param>
    /// <returns>保持物理顺序的原Band引用快照，不是首行数据或独立报表副本。</returns>
    public static IReadOnlyList<ReportBand> GetGroupingDataBands(ReportPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return BandLayoutPlanner.GetRootDataBands(page).Where(band => !string.IsNullOrWhiteSpace(band.DataSourceName)).ToArray();
    }

    /// <summary>发现过滤条件所有潜在分支的字段路径；比较字面量不算字段，保留原运行语法边界。</summary>
    /// <param name="expression">数据带过滤条件；空白条件不含引用。设计期最多2048字符、32层，超限抛出ArgumentException，不影响运行时规则。</param>
    /// <returns>去重字段路径，复杂或不支持的正文保持为路径，供调用方显示未验证提示。</returns>
    public static IReadOnlyList<string> GetFilterFieldPaths(string? expression) => GetFilterFieldPaths(expression, null);

    /// <summary>按数据带的实际行源提取过滤引用，同一列的旧式 Fields 和显式源名写法只返回一次。</summary>
    /// <param name="expression">数据带过滤表达式，空白时无引用。</param>
    /// <param name="dataSourceName">实际行源内部名，未知时不移除显式源名。</param>
    /// <returns>按出现顺序去重的相对字段路径，不包含比较字面量。</returns>
    /// <exception cref="ArgumentException">表达式超过 2048 字符或递归分析超过 32 层。</exception>
    public static IReadOnlyList<string> GetFilterFieldPaths(string? expression, string? dataSourceName)
    {
        if (string.IsNullOrWhiteSpace(expression)) return [];
        if (expression.Length > 2048) throw new ArgumentException("过滤引用分析超过2048字符，请在完整预览中验证。", nameof(expression));
        return BandRowProcessor.GetFilterFieldPaths(expression, dataSourceName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>只返回实际生效的排序字段；有有效多键时忽略兼容单键，方向None或空表达式不生效。</summary>
    /// <param name="band">待检查数据带；不会修改其排序集合。</param>
    /// <returns>物理多键下标及字段路径；下标为空代表兼容SortExpression入口。</returns>
    public static IReadOnlyList<(int? SortIndex, string FieldPath)> GetSortFieldPaths(ReportBand band)
    {
        ArgumentNullException.ThrowIfNull(band);
        int previousIndex = -1;
        return BandRowProcessor.GetEffectiveSorts(band).Select(sort =>
        {
            // 集合允许同一对象出现多次，定位须按物理出现顺序，不能全部落到IndexOf的首项。
            int index = band.Sorts.FindIndex(previousIndex + 1, item => ReferenceEquals(item, sort));
            if (index >= 0) previousIndex = index;
            return (index < 0 ? (int?)null : index, BandRowProcessor.NormalizeField(sort.Expression, band.DataSourceName));
        }).ToArray();
    }
}
