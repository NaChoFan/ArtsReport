using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Layout;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private readonly Dictionary<ReportValidationIssue, (ReportComponent Component, TableCell? Cell)> _expressionIssueTargets = [];

    /// <summary>补充设计器表达式引用问题；不更改共用结构校验器的保存规则，不取数或执行脚本。</summary>
    private IReadOnlyList<ReportValidationIssue> ValidateExpressionReferences()
    {
        _expressionIssueTargets.Clear();
        List<ReportValidationIssue> issues = ValidateBandExpressionReferences().ToList();
        foreach (ReportPage page in Report.Pages)
        foreach (ReportBand band in page.Bands)
        foreach (ReportComponent component in EnumerateComponents(band.Components))
        {
            string path = $"页面/{page.Name}/Band/{band.Name}/组件/{component.Name}";
            // 子带只继承父记录及其源；父链无效时保持未知，不能退回子带另一源制造确定性。
            string? rowSource = band.Kind == ReportBandKind.Child
                ? ReportBandExpressionReferences.GetChildRowOwner(page, band)?.DataSourceName : band.DataSourceName;
            foreach (var item in ComponentExpressions(component, rowSource))
                CheckRowContexts(item.Expression, item.Source, item.Property, null, item.IndependentSource);
            if (component is TableObject table)
                for (int row = 0; row < table.Rows.Count; row++)
                for (int column = 0; column < table.Rows[row].Cells.Count; column++)
                {
                    TableCell cell = table.Rows[row].Cells[column];
                    if (cell.AllowExpressions)
                        foreach (var fragment in TextExpressions(cell.Expression, cell.Text, null))
                            CheckRowContexts(fragment.Code, rowSource, $"行{row + 1}/列{column + 1}/{fragment.Property}", cell, false);
                    // AllowExpressions只控制正文；独立条件仍参与布局，不能随正文开关漏检。
                    foreach (var condition in ConditionExpressions(cell.ConditionalFormats))
                        CheckRowContexts(condition.Code, rowSource, $"行{row + 1}/列{column + 1}/{condition.Property}", cell, false);
                }

            if (component is MatrixObject matrix)
                foreach (var role in EnumerateMatrixAppearanceRoles(matrix))
                foreach (var condition in ConditionExpressions(role.Cell.ConditionalFormats))
                foreach (var reference in role.IsBodyRole ? DesignerExpressionReferences.CheckMatrixCondition(Report, matrix.Name, condition.Code)
                    : DesignerExpressionReferences.Check(Report, null, condition.Code))
                {
                    string property = role.Property + "/" + condition.Property;
                    if (reference.Reference.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase))
                    {
                        // 正文角色在聚合后清空普通当前行；不能借宿主/Matrix字段架构制造运行可读的保证。
                        // 不支持的表头/行标题已有共用结构Error，保持其规则，不重复降级为另一套Warning。
                        if (role.IsBodyRole) PublishAt(property, null, ("EXPRESSION_MATRIX_CONDITION_ROW_UNAVAILABLE",
                            $"矩阵正文角色条件没有普通当前记录，{reference.Reference}不能按宿主或独立表架构保证可读；请使用Value或矩阵聚合变量并完整预览。", ReportValidationSeverity.Warning));
                    }
                    else PublishAt(property, null, ("EXPRESSION_" + reference.Code, reference.Message,
                        reference.IsError ? ReportValidationSeverity.Error : ReportValidationSeverity.Warning));
                }

            if (component is MatrixObject cornerMatrix)
                foreach (var corner in ReportMatrixExpressionReferences.NativeCornerCells(cornerMatrix))
                if (corner.Cell.AllowExpressions)
                    foreach (var fragment in TextExpressions(corner.Cell.Expression, corner.Cell.Text, null))
                        // 角区物化发生在Matrix恢复宿主上下文之后，不是逐记录聚合帧，也不是普通Table的Cell目标。
                        CheckRowContexts(fragment.Code, rowSource, corner.Property + "/" + fragment.Property, null, false);

            // 组带的实际计划行来自每个根数据带，不能用组带自身源名替代；自有源和纯参数不逐根重复。
            void CheckRowContexts(string? expression, string? source, string property, TableCell? cell, bool independentSource)
            {
                if (independentSource || band.Kind is not (ReportBandKind.GroupHeader or ReportBandKind.GroupFooter)
                    || string.IsNullOrWhiteSpace(expression) || DesignerExpressionReferences.FieldPaths(expression).Count == 0)
                {
                    Check(expression, source, property, cell, independentSource);
                    return;
                }
                var roots = ReportBandExpressionReferences.GetGroupingDataBands(page);
                if (roots.Count == 0) Check(expression, null, property, cell, false);
                foreach (ReportBand root in roots)
                    Check(expression, root.DataSourceName, roots.Count > 1 ? $"根带/{root.Name}/数据源/{root.DataSourceName}/{property}" : property, cell, false);
            }

            void Check(string? expression, string? source, string property, TableCell? cell, bool independentSource)
            {
                if (string.IsNullOrWhiteSpace(expression)) return;
                bool unknownIndependentSource = independentSource && component is (MatrixObject or ChartObject) && string.IsNullOrWhiteSpace(source);
                bool unverifiedRow = !independentSource && band.Kind != ReportBandKind.Data;
                if (unverifiedRow && DesignerExpressionReferences.FieldPaths(expression).Count > 0)
                    Publish("EXPRESSION_ROW_CONTEXT_UNVERIFIED", DescribeBandRowContext(band), ReportValidationSeverity.Warning);
                if (unknownIndependentSource && DesignerExpressionReferences.FieldPaths(expression).Count > 0)
                    Publish("EXPRESSION_INDEPENDENT_SOURCE_UNVERIFIED", "组件未设置自有数据源，运行时按第一张可用表回退，不继承外层带；请明确选源后完整预览。", ReportValidationSeverity.Warning);
                if (component is ChartObject && independentSource && !string.IsNullOrWhiteSpace(source)
                    && !Report.DataSources.Any(item => item.Enabled && string.Equals(item.Name, source, StringComparison.OrdinalIgnoreCase))
                    && DesignerExpressionReferences.FieldPaths(expression).Count > 0)
                    Publish("EXPRESSION_CHART_SOURCE_FALLBACK_POSSIBLE", "图表声明源不存在或禁用，历史运行规则仍可能回退第一张表；请修正源配置，避免误用其他表。", ReportValidationSeverity.Warning);
                foreach (var reference in DesignerExpressionReferences.Check(Report, source, expression))
                {
                    // 组头/页眉等的行来自布局阶段，不能仅凭Band.DataSourceName承诺其行上下文正确。
                    bool uncertainRow = ((!independentSource && band.Kind != ReportBandKind.Data) || unknownIndependentSource) &&
                        reference.Reference.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase);
                    Publish("EXPRESSION_" + reference.Code, (uncertainRow ? (unknownIndependentSource ? "组件独立行源尚未确定，请勿按外层带字段推断。" : "非数据带行上下文需完整预览验证。") : "") + reference.Message,
                        reference.IsError && !uncertainRow ? ReportValidationSeverity.Error : ReportValidationSeverity.Warning);
                }
                void Publish(string code, string message, ReportValidationSeverity severity)
                    => PublishAt(property, cell, (code, message, severity));
            }

            // 所有静态引用问题共用发布与实际对象归属，不为矩阵角色创建另一套选择模型。
            void PublishAt(string property, TableCell? cell, (string Code, string Message, ReportValidationSeverity Severity) item)
            {
                ReportValidationIssue issue = new() { Code = item.Code, Severity = item.Severity, Message = item.Message,
                    Path = path + "/" + property, ObjectId = component.Id };
                issues.Add(issue);
                _expressionIssueTargets[issue] = (component, cell);
            }
        }
        return issues;
    }

    /// <summary>说明实际布局的行来源，不把非数据带的DataSourceName误解释为独立迭代；仍需用完整预览验证分页与关系。</summary>
    private static string DescribeBandRowContext(ReportBand band) => band.Kind switch
    {
        ReportBandKind.Child => "子带使用父带计划的当前行，不按自身数据源名单独迭代。跨源逐行内容请使用匹配数据带或明确的关系，并核对完整预览。",
        ReportBandKind.GroupHeader when band.RepeatOnEveryPage => "组头/组尾初次按组内首行/末行计划；重复组头在根带自然换页时使用触发新页的根记录，嵌套明细换页时保留所属根记录，不借明细行；不保证仍是整个组的首行。固定组信息请用明确参数或核对分组汇总，并验证完整预览。",
        ReportBandKind.GroupHeader or ReportBandKind.GroupFooter => "组头/组尾使用分组规划选定的首行/末行，不按自身数据源名单独取数。请核对分组、关系及完整预览中的实际值。",
        ReportBandKind.ReportTitle or ReportBandKind.ReportSummary => "标题/汇总带不迭代数据行，直接字段可能为空。固定信息请用参数，统计请用汇总表达式，并核对完整预览。",
        ReportBandKind.PageFooter => "页脚直接字段受分页时机影响，可能读到触发换页的下一条记录，末页提交时也可能为空；不是本页最后一条记录。固定信息请用参数，统计请用页级汇总，并验证完整预览。",
        ReportBandKind.PageHeader or ReportBandKind.Overlay => "页眉/叠加在第一页可能没有当前行，自然换页时可能使用触发新页的记录；数据源名不保证独立取该表首行。固定信息请用参数，逐行内容请放数据带，并验证完整预览。",
        _ => "页眉/页脚/叠加带受分页时机影响，不凭数据源名切换当前行。逐行内容请放数据带，固定信息请用参数，并核对完整预览。",
    };

    /// <summary>列出实际参与求值的属性与正文代码片段；静态文字由共用边界解析器分离，不按整段C#扫描。</summary>
    private static IEnumerable<(string? Expression, string? Source, string Property, bool IndependentSource)> ComponentExpressions(ReportComponent component, string? bandSource)
    {
        // Chart/Matrix自身条件在自有数据计算后使用已恢复的宿主行，不继承其独立取表上下文。
        if (!string.IsNullOrWhiteSpace(component.VisibleExpression)) yield return (component.VisibleExpression, bandSource, nameof(component.VisibleExpression), false);
        if (!string.IsNullOrWhiteSpace(component.PrintableExpression)) yield return (component.PrintableExpression, bandSource, nameof(component.PrintableExpression), false);
        if (!string.IsNullOrWhiteSpace(component.ExportableExpression)) yield return (component.ExportableExpression, bandSource, nameof(component.ExportableExpression), false);
        foreach (var condition in ConditionExpressions(component.ConditionalFormats))
            yield return (condition.Code, bandSource, condition.Property, false);
        if (component is TextObject text && text.AllowExpressions)
            foreach (var fragment in TextExpressions(text.Expression, text.Text, text.Brackets))
                yield return (fragment.Code, bandSource, fragment.Property, false);
        if (component is RichTextObject rich)
            foreach (var fragment in RichTextExpressions(rich))
                yield return (fragment.Code, bandSource, fragment.Property, false);
        string? direct = component switch
        {
            GaugeObject gauge => gauge.Expression,
            BarcodeObject barcode => barcode.Expression,
            CheckBoxObject check => check.Expression,
            PictureObject picture => picture.ImageSourceExpression, _ => null,
        };
        if (direct is not null) yield return (direct, bandSource, component is PictureObject ? "ImageSourceExpression" : "Expression", false);
        if (component is RFIDLabel label)
        {
            if (!string.IsNullOrWhiteSpace(label.EpcBank.Expression))
                yield return (label.EpcBank.Expression, bandSource, "EpcBank.Expression", false);
            if (!string.IsNullOrWhiteSpace(label.UserBank.Expression))
                yield return (label.UserBank.Expression, bandSource, "UserBank.Expression", false);
        }
        if (component is MatrixObject matrix)
        {
            string? source = string.IsNullOrWhiteSpace(matrix.DataSourceName) ? null : matrix.DataSourceName;
            foreach (var item in ReportMatrixExpressionReferences.Find(matrix))
                yield return (item.Expression, source, item.Property, true);
        }
        if (component is ChartObject chart)
        {
            foreach (var item in ReportChartExpressionReferences.Find(chart))
                yield return (item.Expression, item.Source, item.Property, true);
        }
    }

    /// <summary>列出独立条件的潜在引用；不求值、不推断bool，空项及重复对象不改变源物理下标。</summary>
    private static IEnumerable<(string Code, string Property)> ConditionExpressions(IReadOnlyList<ReportConditionalFormat> conditions)
    {
        for (int index = 0; index < conditions.Count; index++)
            if (!string.IsNullOrWhiteSpace(conditions[index].Condition))
                yield return (conditions[index].Condition, $"ConditionalFormats/{index + 1}/Condition");
    }

    /// <summary>显式Expression优先；否则只检查运行时会求值的完整正文片段，未闭合尾部沿用原文语义。</summary>
    private static IEnumerable<(string Code, string Property)> TextExpressions(string? expression, string text, string? brackets)
    {
        if (!string.IsNullOrWhiteSpace(expression))
        {
            yield return (expression, "Expression");
            yield break;
        }
        var (open, close) = ReportTextExpressionParser.ResolveDelimiters(brackets);
        var fragments = ReportTextExpressionParser.Find(text, open, close);
        for (int index = 0; index < fragments.Count; index++)
        {
            var fragment = fragments[index];
            yield return (fragment.InnerText, $"Text/表达式{index + 1}/字符{fragment.Index + 1}");
        }
    }

    /// <summary>富文本只检查实际求值片段，HTML/纯文本共用Text边界；RTF直接共用正式运行的历史正则政策。</summary>
    private static IEnumerable<(string Code, string Property)> RichTextExpressions(RichTextObject rich)
    {
        if (!rich.IsRtf || !string.IsNullOrWhiteSpace(rich.Expression))
        {
            foreach (var fragment in TextExpressions(rich.Expression, rich.Content, null))
                yield return (fragment.Code, fragment.Property.StartsWith("Text/", StringComparison.Ordinal) ? "Content/" + fragment.Property[5..] : fragment.Property);
            yield break;
        }
        var fragments = ReportRtfExpressionParser.Find(rich.Content);
        for (int index = 0; index < fragments.Count; index++)
            yield return (fragments[index].Expression, $"Content/表达式{index + 1}/字符{fragments[index].Index + 1}");
    }

    /// <summary>撤下失效的表达式、重叠位置和单元格引用。替换模板时一并清除旧对象定位。</summary>
    /// <param name="documentChanged">新建、加载和历史还原均会替换对象实例，即使标识相同也不复用旧问题。</param>
    private void InvalidateValidationIssues(bool documentChanged = false)
    {
        if (documentChanged) ValidationIssues = [];
        else if (_expressionIssueTargets.Count != 0 || _bandExpressionIssueTargets.Count != 0 ||
            ValidationIssues.Any(issue => issue.Code == "FIELD_TEXT_OVERLAP"))
            ValidationIssues = ValidationIssues.Where(issue => issue.Code != "FIELD_TEXT_OVERLAP" &&
                !_expressionIssueTargets.ContainsKey(issue) && !_bandExpressionIssueTargets.ContainsKey(issue)).ToArray();
        _expressionIssueTargets.Clear();
        _bandExpressionIssueTargets.Clear();
    }
}
