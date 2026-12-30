using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 按 FastReport 的“当前子数据源.父数据源.字段”语义解析关联父表字段，并支持沿多级关系继续向上导航。
/// </summary>
internal sealed class ReportRelationNavigator
{
    private readonly ReportExecutionContext _context;
    private readonly IReadOnlyList<ReportDataRelation> _relations;
    private readonly Dictionary<ReportDataRelation, ParentIndex> _parentIndexes = [];

    /// <summary>使用当前报表的运行表和 Dictionary 关系创建导航器。</summary>
    public ReportRelationNavigator(ReportExecutionContext context, IReadOnlyList<ReportDataRelation> relations)
    {
        _context = context;
        _relations = relations;
    }

    /// <summary>从当前子行沿父数据源路径查找最终字段；路径无效或任一级没有匹配行时返回空。</summary>
    public object? Resolve(string currentDataSourceName, ReportDataRow currentRow, string relationPath)
    {
        string[] segments = relationPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length < 2) return null;

        string sourceName = currentDataSourceName;
        ReportDataRow row = currentRow;
        for (int index = 0; index < segments.Length - 1; index++)
        {
            // 父行也可能含JSON路径/字面量点号键；完整剩余键应优先，不把它错误拆成另一层关系。
            if (row.TryGet(string.Join('.', segments[index..]), out object? direct)) return direct;
            string parentReference = segments[index];
            ReportDataRelation? relation = ReportRelationReferences.EnumerateParentRelations(_relations, sourceName, parentReference).FirstOrDefault(item => item.Enabled);
            if (relation is null || !TryFindParent(relation, row, out ReportDataRow? parentRow) || parentRow is null) return null;
            sourceName = relation.ParentDataSourceName;
            row = parentRow;
        }

        return row.Get(segments[^1]);
    }

    /// <summary>供下拉候选和排版共用，先按关联键定位主表行，再精确比较主表的选项文字。</summary>
    internal bool MatchesParent(ReportDataRelation relation, ReportDataRow row, string field, string choice) =>
        TryFindParent(relation, row, out var parent) && parent is not null && parent.TryGet(field, out var value) &&
        string.Equals(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), choice, StringComparison.Ordinal);

    /// <summary>按当前关系的主键索引返回明细所归属的原始主行。供关联字段导航和级联筛选复用。</summary>
    internal bool TryFindParent(ReportDataRelation relation, ReportDataRow childRow, out ReportDataRow? parentRow)
    {
        if (!_parentIndexes.TryGetValue(relation, out ParentIndex? index))
        {
            index = CreateParentIndex(relation);
            _parentIndexes[relation] = index;
        }
        return index.TryFind(childRow, out parentRow);
    }

    private ParentIndex CreateParentIndex(ReportDataRelation relation)
    {
        var (parentColumns, childColumns) = ReportRelationReferences.GetKeyColumns(relation);
        if (parentColumns.Length == 0 || parentColumns.Length != childColumns.Length ||
            !_context.TryGetTable(relation.ParentDataSourceName, out ReportDataTable? parentTable) || parentTable is null)
        {
            return ParentIndex.Invalid;
        }
        return new ParentIndex(parentColumns, childColumns, parentTable.Rows);
    }

    /// <summary>缓存某一关系的父行复合键，重复表达式求值不再扫描主表。</summary>
    private sealed class ParentIndex
    {
        public static ParentIndex Invalid { get; } = new([], [], []);
        private readonly string[] _childColumns;
        private readonly Dictionary<string, ReportDataRow> _rowsByKey = new(StringComparer.OrdinalIgnoreCase);

        public ParentIndex(string[] parentColumns, string[] childColumns, IEnumerable<ReportDataRow> parentRows)
        {
            _childColumns = childColumns;
            foreach (ReportDataRow row in parentRows)
            {
                // FastReport 关系语义要求父键唯一；重复时保留第一行，使结果稳定且不随遍历回写变化。
                if (ReportRelationKey.TryCreate(row, parentColumns, out string key)) _rowsByKey.TryAdd(key, row);
            }
        }

        public bool TryFind(ReportDataRow childRow, out ReportDataRow? parentRow)
        {
            parentRow = null;
            return ReportRelationKey.TryCreate(childRow, _childColumns, out string key) && _rowsByKey.TryGetValue(key, out parentRow);
        }
    }
}
