using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Designer.WebAssembly.State;

public sealed partial class DesignerState
{
    private const string RuntimeExpressionIssueCode = "EXPRESSION_RUNTIME_COMPONENT_FAILED";

    /// <summary>每次正式布局尝试撤下旧运行问题，但不清除静态引用诊断；不保存异常对象、表达式或数据行。</summary>
    private void ClearRuntimeExpressionIssues()
    {
        foreach (var issue in _expressionIssueTargets.Keys.Where(item => item.Code == RuntimeExpressionIssueCode).ToArray())
            _expressionIssueTargets.Remove(issue);
        ValidationIssues = ValidationIssues.Where(issue => issue.Code != RuntimeExpressionIssueCode).ToArray();
    }

    /// <summary>只接收当前报告实际组件；外部子报表无法定位到当前画布的对象不能借稳定ID映射。</summary>
    private static bool ContainsRuntimeComponent(ReportDocument owner, ReportComponent component) => owner.Pages
        .SelectMany(page => page.Bands).Any(band => EnumerateComponents(band.Components).Any(item => ReferenceEquals(item, component)));

    /// <summary>失败后复核报告与预览数据世代，复用原组件选择链发布首个可定位的深层表达式错误。</summary>
    private void PublishRuntimeExpressionFailure(ReportDocument owner, int version,
        (ReportComponent Component, TableCell? Cell, (int Ordinal, int Character)? Fragment, string? ComponentProperty) target)
    {
        var (component, cell, fragment, componentProperty) = target;
        if (!ReferenceEquals(owner, Report) || version != _previewDataVersion) return;
        foreach (ReportPage page in owner.Pages)
        foreach (ReportBand band in page.Bands)
        {
            if (!EnumerateComponents(band.Components).Any(item => ReferenceEquals(item, component))) continue;
            string property = "运行时表达式";
            if (componentProperty is not null) property = componentProperty + "/运行时表达式";
            if (component is MatrixObject && componentProperty is not null && fragment is { } cornerPosition)
                property = $"{componentProperty}/Text/表达式{cornerPosition.Ordinal + 1}/字符{cornerPosition.Character + 1}/运行时表达式";
            if (component is TextObject && fragment is { } position)
                property = $"Text/表达式{position.Ordinal + 1}/字符{position.Character + 1}/运行时表达式";
            if (component is RichTextObject && fragment is { } richPosition)
                property = $"Content/表达式{richPosition.Ordinal + 1}/字符{richPosition.Character + 1}/运行时表达式";
            TableCell? locatedCell = null;
            if (component is TableObject table && cell is not null)
            {
                int rowIndex = table.Rows.FindIndex(row => row.Cells.Any(item => ReferenceEquals(item, cell)));
                if (rowIndex >= 0)
                {
                    int columnIndex = table.Rows[rowIndex].Cells.FindIndex(item => ReferenceEquals(item, cell));
                    property = $"行{rowIndex + 1}/列{columnIndex + 1}/运行时表达式";
                    if (fragment is { } cellPosition)
                        property = $"行{rowIndex + 1}/列{columnIndex + 1}/Text/表达式{cellPosition.Ordinal + 1}/字符{cellPosition.Character + 1}/运行时表达式";
                    if (componentProperty is not null)
                        property = $"行{rowIndex + 1}/列{columnIndex + 1}/{componentProperty}/运行时表达式";
                    locatedCell = cell;
                }
            }
            ReportValidationIssue issue = new() { Code = RuntimeExpressionIssueCode, Severity = ReportValidationSeverity.Error,
                ObjectId = component.Id, Path = $"页面/{page.Name}/Band/{band.Name}/组件/{component.Name}/{property}",
                Message = locatedCell is not null ? (fragment is not null
                    ? "普通表格正文表达式失败，已保留物理行列、片段序号及UTF-16字符位置；点击选择单元格，不代表业务行号或自动文字选区。"
                    : componentProperty is not null
                        ? "普通表格条件表达式失败，路径保留源格物理行列及条件规则序号；点击选择单元格，不代表业务行号或自动打开条件编辑器。"
                        : "普通表格单元格在完整预览/导出布局时发生表达式错误，已保留物理行列定位；不代表分页后的业务数据行序号。")
                    : fragment is not null ? (component is MatrixObject
                        ? "原生矩阵角区正文表达式失败，路径保留源格、片段序号及UTF-16起点；点击选择矩阵，不代表普通Table源格、业务行或显示文字选区。"
                        : component is RichTextObject
                            ? "富文本内嵌表达式失败，路径保留源Content片段序号及UTF-16起点；不是解码后文字位置，点击选择组件、不自动选中文字。"
                            : "Text正文内嵌表达式失败，路径保留片段序号与UTF-16字符位置；点击选择组件，暂不自动选中文字。")
                    : componentProperty is not null ? (componentProperty.StartsWith("ConditionalFormats/", StringComparison.Ordinal)
                        ? "组件自身条件表达式失败，已保留规则物理序号；点击选择实际组件，不代表正文片段、单元格或业务行号。"
                        : component is ChartObject
                            ? "图表分类或数值表达式失败，已保留模板属性及系列物理位置；点击选择图表，不代表动态数据点或业务行号。"
                            : "交叉表表达式求值失败，已保留模板属性、源格或条件规则位置；共享源格不猜唯一角色。点击选择交叉表，不代表动态结果单元格或业务行号。")
                    : "组件表达式在完整预览/导出布局时失败，已保留组件定位。请检查其表达式与格式。" };
            ValidationIssues = ValidationIssues.Append(issue).ToArray();
            _expressionIssueTargets[issue] = (component, locatedCell);
            return;
        }
    }
}
