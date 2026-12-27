using ArtsReport.Core;

namespace ArtsReport.Scripting;

internal sealed partial class CSharpReportExpression
{
    /// <summary>仅用宿主声明确认完整父关系字段；不试取值、不以别名/注册引用名或其他表首行推断关系。</summary>
    private bool IsDeclaredRelatedField(string path)
    {
        if (_document is null || string.IsNullOrWhiteSpace(_currentSourceName)) return false;
        string[] segments = path.Split('.');
        string source = _currentSourceName;
        for (int index = 0; index < segments.Length - 1; index++)
        {
            // 与正式Navigator共用匹配谓词和首个启用项顺序，避免另造关系别名政策。
            var relation = ReportRelationMetadata.EnumerateParentRelations(_document.DataRelations, source, segments[index])
                .FirstOrDefault(item => item.Enabled);
            if (relation is null) return false;
            var parent = _document.FindDataSource(relation.ParentDataSourceName);
            if (parent is null) return false;
            string remainder = string.Join('.', segments[(index + 1)..]);
            if (parent.Fields.Any(field => field.Enabled &&
                (string.Equals(field.Name, remainder, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(field.Path?.Trim(), remainder, StringComparison.OrdinalIgnoreCase)))) return true;
            source = parent.Name;
        }
        return false;
    }
}
