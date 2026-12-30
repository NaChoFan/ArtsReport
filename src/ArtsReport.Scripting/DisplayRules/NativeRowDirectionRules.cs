using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>静态提取数据带 BeforePrint 中由布尔列决定的文字方向，只读取当前行，不运行脚本。</summary>
public static class NativeRowDirectionRules
{
    /// <summary>整份脚本只能包含同步方向处理器。允许同带的其他文本跟随第一个文本，禁止跨带引用和附加操作。</summary>
    /// <param name="report">带原生声明、数据字典和同名事件绑定的报表。</param>
    /// <param name="cancellationToken">检查原生声明和组件时的取消令牌。</param>
    /// <returns>仅对绑定目标读取当前行布尔值的函数。任一声明无法完整确认时返回空。</returns>
    public static Func<ReportComponent, ReportExecutionContext, bool>? Create(
        ReportDocument report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(report.ScriptCode) || !report.ScriptCode.Contains("RightToLeft", StringComparison.Ordinal)
            || !string.IsNullOrWhiteSpace(report.StartReportEvent) || !string.IsNullOrWhiteSpace(report.FinishReportEvent)) return null;
        var tokens = DisplayRuleTokens.Read(report.ScriptCode, cancellationToken);
        if (tokens is null || !NativeDisplayRules.ReadHeader(tokens)) return null;
        var bands = report.Pages.SelectMany(page => page.Bands).ToArray();
        var targets = new Dictionary<string, ReportComponent?>(StringComparer.Ordinal);
        foreach (var component in bands.SelectMany(band => band.Components))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!targets.TryAdd(component.Name, component)) targets[component.Name] = null;
        }
        Dictionary<ReportComponent, (string Table, string Column)> bindings = [];
        HashSet<string> methods = new(StringComparer.Ordinal);
        while (tokens.Take("private", "void"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!tokens.Identifier(out var handler) || !methods.Add(handler) || !tokens.Take("(", "object")
                || !tokens.Identifier(out var sender) || !tokens.Take(",", "EventArgs") || !tokens.Identifier(out var args)
                || args == sender || !tokens.Take(")", "{") || !tokens.Identifier(out var first)
                || !tokens.Take(".", "RightToLeft", "=", "(", "(") || !(tokens.Take("Boolean") || tokens.Take("bool"))
                || !tokens.Take(")", "Report", ".", "GetColumnValue", "(") || !tokens.Literal(out var path)
                || !tokens.Take(")", ")", "==", "true", ";")
                || !NativeDisplayRules.SplitColumn(report, path, out var table, out var column)
                || report.FindDataSource(table)?.Fields.Count(field => field.Enabled && field.Name == column
                    && field.DataType is "Boolean" or "System.Boolean" or "bool") != 1) return null;
            var owners = bands.Where(band => band.BeforePrintEvent == handler).Take(2).ToArray();
            if (owners.Length != 1 || owners[0] is not { Kind: ReportBandKind.Data, Visible: true } owner
                || owner.DataSourceName != table) return null;

            string target = first;
            while (true)
            {
                if (target == args || target == sender || targets.GetValueOrDefault(target) is not TextObject text
                    || !owner.Components.Contains(text) || !bindings.TryAdd(text, (table, column))) return null;
                if (tokens.Take("}")) break;
                if (!tokens.Identifier(out target) || !tokens.Take(".", "RightToLeft", "=", first, ".", "RightToLeft", ";")) return null;
            }
        }
        if (bindings.Count == 0 || !tokens.Take("}", "}") || !tokens.AtEnd) return null;
        return (component, context) => bindings.TryGetValue(component, out var source)
            && context.CurrentDataSourceName == source.Table && context.CurrentRow?.Get(source.Column) is true;
    }
}
