using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public static partial class DesignerExpressionReferences
{
    /// <summary>仅解释关系元数据；完整点号字段优先。所有关系结论都为提示，不据静态架构断言父行存在或键唯一。</summary>
    private static DesignerExpressionReferenceIssue InspectRelatedPath(ReportDocument report, ReportDataSource source, string path, string reference)
    {
        if (path.Length > 2048)
            return Advisory("RELATED_PATH_LIMIT", "关系路径超出设计期分析上限（2048字符/32段），请用完整预览验证。");
        string[] segments = path.Split('.');
        if (segments.Length > 32)
            return Advisory("RELATED_PATH_LIMIT", "关系路径超出设计期分析上限（2048字符/32段），请用完整预览验证。");
        for (int index = 0; index < segments.Length; index++)
        {
            string remaining = string.Join('.', segments[index..]);
            ReportDataField? direct = source.Fields.FirstOrDefault(field =>
                string.Equals(field.Name, remaining, StringComparison.OrdinalIgnoreCase) || string.Equals(field.Path?.Trim(), remaining, StringComparison.OrdinalIgnoreCase));
            if (direct is not null)
                return direct.Enabled
                    ? Advisory("RELATED_FIELD_PREVIEW_REQUIRED", $"关系目标字段 {source.Name}.{remaining} 已在架构声明；实际父行匹配、空键及重复键仍须完整预览验证。")
                    : Advisory("RELATED_FIELD_DISABLED", $"关系目标字段 {source.Name}.{remaining} 已禁用；请核对完整预览，未声明的直接点号键仍可能改变运行解析。");
            if (source.Fields.Count == 0)
                return Advisory("RELATED_SCHEMA_UNAVAILABLE", $"关系目标源 {source.Name} 尚无字段架构，不能确定剩余路径 {remaining}。");
            if (index == segments.Length - 1)
                return Advisory("RELATED_FIELD_NOT_FOUND", $"关系目标源 {source.Name} 尚未声明字段 {remaining}，请补架构并用完整预览核对。");
            var candidates = ReportRelationReferences.FindParentRelations(report.DataRelations, source.Name, segments[index]);
            var enabled = candidates.Where(item => item.Enabled).ToArray();
            if (enabled.Length == 0)
                return candidates.Count > 0
                    ? Advisory("RELATED_RELATION_DISABLED", $"路径 {remaining} 只有禁用关系，不能据此导航父表；请核对直接点号键及完整预览。")
                    : Advisory("RELATED_FIELD_UNVERIFIED", $"路径 {remaining} 未在字段架构或当前子源关系中声明；不按显示别名猜测，请用完整预览验证。");
            if (enabled.Length > 1)
                return Advisory("RELATED_RELATION_AMBIGUOUS", $"父引用 {segments[index]} 匹配多个启用关系；运行沿声明顺序选首项，请明确关系名并用完整预览核对。");
            var relation = enabled[0];
            var parents = report.DataSources.Where(item => string.Equals(item.Name, relation.ParentDataSourceName, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (parents.Length != 1 || !parents[0].Enabled)
                return Advisory("RELATED_SOURCE_UNAVAILABLE", $"关系父源 {relation.ParentDataSourceName} 不存在、禁用或有重名，无法确定后续字段。");
            var keys = ReportRelationReferences.GetKeyColumns(relation);
            if (keys.Parent.Length == 0 || keys.Parent.Length != keys.Child.Length)
                return Advisory("RELATED_KEY_INVALID", $"关系 {relation.Name} 的父子键为空或数量不一致；没有读取数据或尝试回退其他来源。");
            source = parents[0];
        }
        return Advisory("RELATED_FIELD_UNVERIFIED", "关系路径未能在设计期确定，请用完整预览验证。");

        DesignerExpressionReferenceIssue Advisory(string code, string message) => new(code, reference, message, false);
    }
}
