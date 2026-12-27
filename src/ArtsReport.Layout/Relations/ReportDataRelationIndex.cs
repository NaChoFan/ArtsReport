using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>
/// 为一个启用的主从关系建立复合键索引，使嵌套 DataBand 不必为每条主记录扫描全部从表。
/// </summary>
internal sealed class ReportDataRelationIndex
{
    private readonly string[] _parentColumns;
    private readonly string[] _childColumns;
    private readonly Dictionary<string, List<ReportDataRow>> _rowsByKey = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>使用关系定义和从表数据创建索引。</summary>
    public ReportDataRelationIndex(ReportDataRelation relation, ReportDataTable childTable)
    {
        ArgumentNullException.ThrowIfNull(relation);
        ArgumentNullException.ThrowIfNull(childTable);
        _parentColumns = ReportRelationKey.ParseColumns(relation.ParentColumns);
        _childColumns = ReportRelationKey.ParseColumns(relation.ChildColumns);
        IsValid = relation.Enabled && _parentColumns.Length > 0 && _parentColumns.Length == _childColumns.Length;
        if (!IsValid) return;
        foreach (ReportDataRow row in childTable.Rows)
        {
            // 缺失关联字段不能作为null键加入索引，否则会把不同单据的缺列明细合到一起。
            if (!ReportRelationKey.TryCreate(row, _childColumns, out string key)) continue;
            if (!_rowsByKey.TryGetValue(key, out List<ReportDataRow>? rows)) _rowsByKey[key] = rows = [];
            rows.Add(row);
        }
    }

    /// <summary>获取关系列是否完整且数量一致。</summary>
    public bool IsValid { get; }

    /// <summary>按主表当前行返回匹配的从表行；找不到时返回空集合。</summary>
    public IReadOnlyList<ReportDataRow> FindChildren(ReportDataRow parentRow)
    {
        ArgumentNullException.ThrowIfNull(parentRow);
        return IsValid && ReportRelationKey.TryCreate(parentRow, _parentColumns, out string key)
            && _rowsByKey.TryGetValue(key, out List<ReportDataRow>? rows) ? rows : [];
    }

}
