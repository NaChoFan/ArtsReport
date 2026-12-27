using ArtsReport.Core;

namespace ArtsReport.Layout;

/// <summary>关系导航和设计期诊断共用的元数据匹配；不读取数据行、不建立索引或访问外部数据。</summary>
public static class ReportRelationReferences
{
    /// <summary>按当前子源及父引用查找候选，保留声明顺序和禁用项供诊断；运行方仍只选首个启用关系。</summary>
    /// <param name="relations">当前报告的关系定义。</param>
    /// <param name="childSourceName">当前子数据源内部名称。</param>
    /// <param name="parentReference">父源内部名或关系Name；不按Alias或ReferenceName猜测。</param>
    /// <returns>原关系引用的只读接口快照，不代表存在匹配父行。</returns>
    public static IReadOnlyList<ReportDataRelation> FindParentRelations(IEnumerable<ReportDataRelation> relations, string childSourceName, string parentReference)
    {
        ArgumentNullException.ThrowIfNull(relations);
        return EnumerateParentRelations(relations, childSourceName, parentReference).ToArray();
    }

    /// <summary>运行时惰性枚举保持原首项匹配成本，诊断快照也从同一谓词生成，不为每行物化候选数组。</summary>
    internal static IEnumerable<ReportDataRelation> EnumerateParentRelations(IEnumerable<ReportDataRelation> relations, string childSourceName, string parentReference) =>
        ReportRelationMetadata.EnumerateParentRelations(relations, childSourceName, parentReference);

    /// <summary>使用正式关系键解析器读取复合列名；空项/数量不等仍由调用方判断，不能据此证明实际父键唯一。</summary>
    /// <param name="relation">关系元数据，不读取父子表。</param>
    /// <returns>父、子列名数组，不包含任何业务值。</returns>
    public static (string[] Parent, string[] Child) GetKeyColumns(ReportDataRelation relation)
    {
        ArgumentNullException.ThrowIfNull(relation);
        return (ReportRelationKey.ParseColumns(relation.ParentColumns), ReportRelationKey.ParseColumns(relation.ChildColumns));
    }
}
