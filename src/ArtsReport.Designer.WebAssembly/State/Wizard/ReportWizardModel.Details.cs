using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State.Wizard;

/// <summary>从当前主表的有效关系生成候选明细列，不取业务行、不修改主表选择。</summary>
internal sealed partial class ReportWizardModel
{
    /// <summary>用户明确选中的主从关系。未选中时只创建普通页面，不自动猜测关联表。</summary>
    internal ReportDataRelation? DetailRelation { get; set; }

    /// <summary>只显示当前文档中已有的关系。校验主从列，避免在键被移除后生成没有明细的报表。</summary>
    /// <param name="report">当前设计器的文档，换稿后旧关系不再可用。</param>
    /// <returns>声明顺序不变、两端都有可用字段且能创建明细列的关系。</returns>
    internal IReadOnlyList<ReportDataRelation> GetDetailRelations(ReportDocument report)
    {
        if (Source is null || !ReferenceEquals(report, _owner)) return [];
        var relations = DesignerState.AvailableDetailRelations(report, Source).ToArray();
        if (relations.Length == 0) return [];

        // 复用向导识别简单字段和内嵌 JSON 的规则。同一张表有多条关系时只读一次字段架构。
        var master = ReadSchema(Source);
        Dictionary<ReportDataSource, ReportWizardModel> schemas = new() { [Source] = master };
        List<ReportDataRelation> available = [];
        foreach (var relation in relations)
        {
            var child = report.FindDataSource(relation.ChildDataSourceName);
            if (child is null || !Sources.Contains(child) || !ReportFieldReference.CanQualifySource(child.Name)) continue;
            if (!schemas.TryGetValue(child, out var detail))
                schemas[child] = detail = ReadSchema(child);
            var (parentKeys, childKeys) = ReportRelationReferences.GetKeyColumns(relation);
            if (parentKeys.All(key => master.Available.Contains(key, StringComparer.OrdinalIgnoreCase))
                && childKeys.All(key => detail.Available.Contains(key, StringComparer.OrdinalIgnoreCase)))
                available.Add(relation);
        }
        return available;
    }

    /// <summary>提交前按对象身份核对，防止同名替换、关系列改变或本次选择失效后创建错误的明细带。</summary>
    /// <param name="report">准备应用页面的当前模板。</param>
    /// <returns>未选择明细或关系仍可用时返回空字符串，其余情况提供操作提示。</returns>
    internal string ValidateDetail(ReportDocument report) =>
        DetailRelation is null || GetDetailRelations(report).Contains(DetailRelation)
            ? "" : "明细关系或关联列已变化，请重新选择有效关系，或取消添加明细。";

    /// <summary>取得明细横排所需的内部字段名和标题。优先显示业务列，只有关联键时仍能查看相应明细。</summary>
    /// <param name="child">已验证关系指向的启用子表。</param>
    /// <param name="relation">当前主从关系，用于识别外键列。</param>
    /// <returns>按字典顺序取得的前六列。标题由数据源定义的显示名或别名提供。</returns>
    internal static (string Name, string Caption)[] DetailColumns(ReportDataSource child, ReportDataRelation relation)
    {
        var detail = ReadSchema(child);
        var keys = ReportRelationReferences.GetKeyColumns(relation).Child;
        var fields = detail.Available.Except(keys, StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
        if (fields.Length == 0) fields = detail.Available.Take(6).ToArray();
        return fields.Select(name => (name, detail.Caption(name))).ToArray();
    }

    /// <summary>只为指定表建立独立的字段选择，避免切换原草稿或读取无关表的内嵌数据。</summary>
    /// <param name="source">从当前文档取到的数据源实例。</param>
    /// <returns>仅引用这张表的临时选列模型。</returns>
    private static ReportWizardModel ReadSchema(ReportDataSource source) =>
        new(new ReportDocument { DataSources = [source] });
}
