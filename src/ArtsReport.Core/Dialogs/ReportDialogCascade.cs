namespace ArtsReport.Core;

/// <summary>为设计器和报表运行期解析一对数据下拉框的关系。只读字典，不访问实际业务数据。</summary>
public static class ReportDialogCascade
{
    /// <summary>从两个显示列找到唯一启用的单键关系，歧义时禁止由声明顺序决定联动。</summary>
    /// <param name="report">拥有数据源和关系的模板。</param>
    /// <param name="master">用于选择主表记录的下拉框。</param>
    /// <param name="detail">只显示对应明细的下拉框。</param>
    /// <returns>从主表指向明细表的唯一关系，缺列、未绑定或不支持的关系返回空。</returns>
    public static ReportDataRelation? FindRelation(ReportDocument report, ReportDialogElement master, ReportDialogElement detail)
    {
        if (master == detail || master.Kind != "ComboBoxControl" || detail.Kind != "ComboBoxControl" ||
            master.Get("DataColumn") is not { } parentColumn || detail.Get("DataColumn") is not { } childColumn) return null;
        var parent = ReportFieldReference.FindSource(parentColumn, report.DataSources, source => source.Name);
        var child = ReportFieldReference.FindSource(childColumn, report.DataSources, source => source.Name);
        if (parent is not { Enabled: true } || child is not { Enabled: true } || parent == child ||
            parentColumn.Length <= parent.Name.Length + 1 || childColumn.Length <= child.Name.Length + 1) return null;
        var candidates = ReportRelationMetadata.EnumerateParentRelations(report.DataRelations, child.Name, parent.Name)
            .Where(item => item.Enabled).Take(2).ToArray();
        return candidates is [var relation] && relation.ParentDataSourceName.Equals(parent.Name, StringComparison.OrdinalIgnoreCase) &&
            SingleKey(relation.ParentColumns) && SingleKey(relation.ChildColumns) ? relation : null;
    }

    private static bool SingleKey(string columns) =>
        !string.IsNullOrWhiteSpace(columns) && columns.IndexOfAny([',', ';']) < 0;
}
