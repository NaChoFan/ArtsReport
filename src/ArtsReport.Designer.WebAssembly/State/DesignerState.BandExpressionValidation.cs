using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private readonly Dictionary<ReportValidationIssue, ReportBand> _bandExpressionIssueTargets = [];
    private static readonly Regex BandFieldPath = new(@"\A[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>按运行时过滤语法核对已声明的参数和字段。排序仍只接受字段。</summary>
    private IReadOnlyList<ReportValidationIssue> ValidateBandExpressionReferences()
    {
        _bandExpressionIssueTargets.Clear();
        List<ReportValidationIssue> issues = [];
        foreach (ReportPage page in Report.Pages)
        foreach (ReportBand band in page.Bands.Where(item => item.Kind == ReportBandKind.Data))
        {
            try
            {
                foreach (string field in ReportBandExpressionReferences.GetFilterFieldPaths(band.FilterExpression, band.DataSourceName))
                {
                    if (field.StartsWith("Parameters.", StringComparison.OrdinalIgnoreCase) &&
                        band.FilterExpression!.Contains("[" + field + "]", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!ReportParameterTree.Enumerate(Report.Parameters).Any(parameter =>
                            parameter.FullName.Equals(field["Parameters.".Length..], StringComparison.OrdinalIgnoreCase)))
                            Publish("EXPRESSION_PARAMETER_NOT_FOUND", $"筛选参数 {field} 未声明。", ReportValidationSeverity.Error, "FilterExpression");
                        continue;
                    }
                    if (Report.Dialogs.SelectMany(dialog => dialog.Controls).Any(control =>
                        string.Equals(control.InputPath(), field, StringComparison.OrdinalIgnoreCase))) continue;
                    Check(field, "FilterExpression");
                }
            }
            catch (ArgumentException)
            {
                Publish("EXPRESSION_BAND_SYNTAX_UNVERIFIED", "过滤条件超出设计期分析上限（2048字符/32层），请在完整预览验证。", ReportValidationSeverity.Warning, "FilterExpression");
            }
            foreach (var sort in ReportBandExpressionReferences.GetSortFieldPaths(band))
                Check(sort.FieldPath, sort.SortIndex is int index ? $"Sorts/{index + 1}/Expression" : "SortExpression");
            if (!string.IsNullOrWhiteSpace(band.IdColumn) || !string.IsNullOrWhiteSpace(band.ParentIdColumn))
            {
                string id = ReportBandExpressionReferences.GetGroupFieldPath(band.IdColumn, band.DataSourceName);
                string parent = ReportBandExpressionReferences.GetGroupFieldPath(band.ParentIdColumn, band.DataSourceName);
                if (id.Length == 0 || parent.Length == 0 || string.Equals(id, parent, StringComparison.OrdinalIgnoreCase))
                    Publish("HIERARCHY_KEYS_INVALID", "请选择两个不同的层级标识列和父标识列。", ReportValidationSeverity.Error, "IdColumn");
                else
                {
                    Check(id, "IdColumn");
                    Check(parent, "ParentIdColumn");
                }
            }

            void Check(string field, string property)
            {
                foreach (var reference in CheckBandFieldReferences(band.DataSourceName, field))
                    Publish("EXPRESSION_" + reference.Code, reference.Message, reference.IsError ? ReportValidationSeverity.Error : ReportValidationSeverity.Warning, property);
            }

            void Publish(string code, string message, ReportValidationSeverity severity, string property)
            {
                AddBandExpressionIssue(issues, (page, band, property), (code, message, severity));
            }
        }
        ValidateGroupExpressionReferences(issues);
        return issues;
    }

    /// <summary>分组键随本页每个有名源根数据带求值，不根据组头自身的DataSourceName猜行源。</summary>
    private void ValidateGroupExpressionReferences(List<ReportValidationIssue> issues)
    {
        foreach (ReportPage page in Report.Pages)
        foreach (ReportBand header in page.Bands.Where(band => band.Kind == ReportBandKind.GroupHeader && !string.IsNullOrWhiteSpace(band.GroupExpression)))
        {
            var roots = ReportBandExpressionReferences.GetGroupingDataBands(page);
            if (roots.Count == 0)
                Publish("EXPRESSION_GROUP_CONTEXT_UNAVAILABLE", "本页没有有名源的根数据带，无法确定分组键行上下文；不会按组头自身数据源猜测。", ReportValidationSeverity.Warning, "GroupExpression");
            if (roots.Count > 1)
                Publish("EXPRESSION_GROUP_MULTIPLE_CONTEXTS", "本页组头会对多个根数据带分别求分组键，组头自身源名不限定作用域，请核对各根带的完整预览。", ReportValidationSeverity.Warning, "GroupExpression");
            foreach (ReportBand root in roots)
            foreach (var reference in CheckBandFieldReferences(root.DataSourceName,
                ReportBandExpressionReferences.GetGroupFieldPath(header.GroupExpression, root.DataSourceName)))
                Publish("EXPRESSION_" + reference.Code, $"根数据带 {root.Name}（源 {root.DataSourceName}）的分组键：{reference.Message}",
                    reference.IsError ? ReportValidationSeverity.Error : ReportValidationSeverity.Warning, $"GroupExpression/根数据带/{root.Name}");

            void Publish(string code, string message, ReportValidationSeverity severity, string property) =>
                AddBandExpressionIssue(issues, (page, header, property), (code, message, severity));
        }
    }

    private IEnumerable<DesignerExpressionReferenceIssue> CheckBandFieldReferences(string? source, string field)
    {
        if (field.Length > 2048 || !BandFieldPath.IsMatch(field))
        {
            yield return new("BAND_SYNTAX_UNVERIFIED", string.Empty, "此带属性按字段路径/受限比较处理，不是通用C#求值；此内容需在完整预览验证。", false);
            yield break;
        }
        foreach (var reference in DesignerExpressionReferences.Check(Report, source, $"[Fields.{field}]")) yield return reference;
    }

    /// <summary>带级问题共用唯一发布/定位登记入口，目标仅存设计会话，不进入模板或撤销快照。</summary>
    private void AddBandExpressionIssue(List<ReportValidationIssue> issues, (ReportPage Page, ReportBand Band, string Property) target,
        (string Code, string Message, ReportValidationSeverity Severity) details)
    {
        ReportValidationIssue issue = new() { Code = details.Code, Message = details.Message, Severity = details.Severity,
            ObjectId = target.Band.Id, Path = $"页面/{target.Page.Name}/Band/{target.Band.Name}/{target.Property}" };
        issues.Add(issue); _bandExpressionIssueTargets[issue] = target.Band;
    }
}
