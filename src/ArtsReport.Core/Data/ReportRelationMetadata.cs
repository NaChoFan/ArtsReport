namespace ArtsReport.Core;

/// <summary>关系声明的共用元数据匹配，不读取行、建立索引或访问业务对象。</summary>
public static class ReportRelationMetadata
{
    /// <summary>按子源和父引用惰性枚举原关系，保留顺序与禁用项；运行方自行选首个启用项。</summary>
    /// <param name="relations">关系声明集合。</param>
    /// <param name="childSourceName">子源内部名，不按别名猜测。</param>
    /// <param name="parentReference">父源内部名或关系Name；不匹配Alias或ReferenceName。</param>
    /// <returns>仅读声明的惰性序列，不代表存在父行或有效连接键。</returns>
    public static IEnumerable<ReportDataRelation> EnumerateParentRelations(IEnumerable<ReportDataRelation> relations,
        string childSourceName, string parentReference)
    {
        ArgumentNullException.ThrowIfNull(relations);
        return relations.Where(item => string.Equals(item.ChildDataSourceName, childSourceName, StringComparison.OrdinalIgnoreCase)
            && (string.Equals(item.ParentDataSourceName, parentReference, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Name, parentReference, StringComparison.OrdinalIgnoreCase)));
    }
}
