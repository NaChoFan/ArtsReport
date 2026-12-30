using ArtsReport.Core;

namespace ArtsReport.Designer.Abstractions;

public sealed partial class ReportTemplateValidator
{
    /// <summary>仅检查同一坐标系内完全重合的可见字段文本。静态背景、条件图层和相邻框不触发警告。</summary>
    /// <param name="report">用于分辨数据源前缀与普通表达式的当前模板。</param>
    /// <param name="components">当前带或直接父容器中的同层对象。</param>
    /// <param name="parentPath">包含上级容器的显示路径。</param>
    /// <param name="issues">每个后放置的重叠字段只追加一次警告，不影响保存和输出。</param>
    private static void ValidateFieldOverlaps(ReportDocument report, IEnumerable<ReportComponent> components,
        string parentPath, List<ReportValidationIssue> issues)
    {
        Dictionary<(double Left, double Top, double Width, double Height), TextObject>? occupied = null;
        foreach (var item in components)
        {
            // 条件和脚本可能让同一位置上的两个字段互斥，静态校验不能保证二者同时出现。
            if (!item.IsVisible || item.RepeatedBandOnly || !string.IsNullOrWhiteSpace(item.VisibleExpression) ||
                item.ConditionalFormats.Count != 0 || item.ScriptEvents.Count != 0) continue;
            if (item is ContainerObject container)
            {
                ValidateFieldOverlaps(report, container.Components, $"{parentPath}/组件/{container.Name}", issues);
                continue;
            }
            if (item is not TextObject { AllowExpressions: true, Width: > 0, Height: > 0, AutoWidth: false, HideZeros: false } text ||
                !string.IsNullOrWhiteSpace(text.HideValue) || !IsFieldText(report, text)) continue;
            occupied ??= [];
            var bounds = (item.Left, item.Top, item.Width, item.Height);
            if (!occupied.TryAdd(bounds, text))
                Add(issues, ReportValidationSeverity.Warning, "FIELD_TEXT_OVERLAP",
                    $"字段文本“{text.Name}”与“{occupied[bounds].Name}”完全重叠，可能遮住内容。",
                    $"{parentPath}/组件/{text.Name}", text.Id);
        }
    }

    /// <summary>识别单个字段表达式，排除参数、合计、带固定前后缀的文字和复合计算。</summary>
    /// <param name="report">提供可用的显式数据源名称。</param>
    /// <param name="text">候选文本对象，优先检查显式表达式。</param>
    /// <returns>内容只引用当前行或某个已声明源的直接字段时为真。</returns>
    private static bool IsFieldText(ReportDocument report, TextObject text)
    {
        string value = (string.IsNullOrWhiteSpace(text.Expression) ? text.Text : text.Expression)?.Trim() ?? string.Empty;
        if (value.Length < 5 || value[0] != '[' || value[^1] != ']') return false;
        string path = value[1..^1];
        if (path.IndexOfAny(['[', ']', '(', ')', '+', '-', '*', '/']) >= 0 || path.EndsWith('.')) return false;
        return path.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase) ||
            ReportFieldReference.FindSource(path, report.DataSources, source => source.Name) is { Enabled: true };
    }
}
