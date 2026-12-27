using ArtsReport.Core;

namespace ArtsReport.Data;

public sealed partial class ObjectDataGraph
{
    /// <summary>连禁用字段也预检，防止计算字段、Path或错误类型覆盖生成键。</summary>
    private static void ValidateFields(Node node, ReportDataSource source)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (ReportDataField field in source.Fields)
        {
            if (!field.Name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (field.Path?.Contains(ReservedPrefix, StringComparison.OrdinalIgnoreCase) == true)
                    throw new ReportDataSourceException("业务字段Path不能使用对象图保留域。");
                continue;
            }
            bool identity = string.Equals(field.Name, RowIdentityField, StringComparison.OrdinalIgnoreCase)
                || (node.Parent is not null && string.Equals(field.Name, ParentIdentityField, StringComparison.OrdinalIgnoreCase));
            // FRX正式读取器将System.Int64规范为Int64，并为平面Column补同名Path；这两种是等价声明，不是业务重映射。
            bool integer64 = field.DataType is "System.Int64" or "Int64";
            bool ownPath = string.IsNullOrWhiteSpace(field.Path) || string.Equals(field.Path.Trim(), field.Name, StringComparison.OrdinalIgnoreCase);
            if (!identity || !seen.Add(field.Name) || !integer64 || !string.IsNullOrWhiteSpace(field.Expression) || !ownPath)
                throw new ReportDataSourceException("对象图保留身份字段定义不合法，不能覆盖或计算生成键。");
        }
        if (!seen.Contains(RowIdentityField) || (node.Parent is not null && !seen.Contains(ParentIdentityField)))
            throw new ReportDataSourceException("对象图必须保留声明的行身份及父身份字段。");
    }

    /// <summary>所需边必须明确存在且启用；不因历史独立子表用法回退到全量明细。</summary>
    private static void ValidateRelation(Node node, IReadOnlyList<ReportDataRelation> relations)
    {
        string name = RelationName(node);
        var matches = relations.Where(relation => string.Equals(relation.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(relation.ReferenceName, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1 || !matches[0].Enabled ||
            !string.Equals(matches[0].ParentDataSourceName, node.Parent!.Name, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(matches[0].ChildDataSourceName, node.Name, StringComparison.OrdinalIgnoreCase) ||
            matches[0].ParentColumns != RowIdentityField || matches[0].ChildColumns != ParentIdentityField)
            throw new ReportDataSourceException("对象图父子关系缺失、禁用、重复或被改写，必须先恢复正确关联再准备。");
    }
}
