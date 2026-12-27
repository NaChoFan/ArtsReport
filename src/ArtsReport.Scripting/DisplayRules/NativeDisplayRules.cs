using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>
/// 从原生模板中静态提取只读的文本和勾选规则。仅识别封闭语法，不解释任意语句或调用模板方法。
/// 每次准备单独创建，规则只绑定当前文档的组件实例，不改变模板、事件或脚本授权。
/// </summary>
public sealed class NativeDisplayRules
{
    private readonly Dictionary<string, ReportComponent?> _targets = new(StringComparer.Ordinal);
    private readonly Dictionary<ReportComponent, Func<ReportExecutionContext, object>> _bindings = [];
    private readonly HashSet<string> _methods = new(StringComparer.Ordinal);

    /// <summary>登记普通带、容器和表格正文格中的对象。重名目标不能推断唯一归属，独立子报表不共用名称域。</summary>
    /// <param name="report">本次准备使用的报表。</param>
    /// <param name="cancellationToken">遍历组件时检查的取消令牌。</param>
    private NativeDisplayRules(ReportDocument report, CancellationToken cancellationToken)
    {
        foreach (var component in EnumerateComponents(report, cancellationToken))
            if (!_targets.TryAdd(component.Name, component)) _targets[component.Name] = null;
    }

    /// <summary>按实例遍历同一名称域内的组件，核对目标和事件订阅时也计入嵌套对象。</summary>
    /// <param name="report">不跨越独立子报表的模板。</param>
    /// <param name="cancellationToken">遍历每个对象前检查的准备取消令牌。</param>
    /// <returns>每个组件实例至多返回一次。</returns>
    internal static IEnumerable<ReportComponent> EnumerateComponents(ReportDocument report, CancellationToken cancellationToken)
    {
        var pending = new Stack<ReportComponent>(report.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
        HashSet<ReportComponent> visited = [];
        while (pending.TryPop(out var component))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visited.Add(component)) continue;
            yield return component;
            if (component is ContainerObject container)
                foreach (var child in container.Components) pending.Push(child);
            if (component is TableObject table)
                foreach (var child in table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Components)) pending.Push(child);
        }
    }

    /// <summary>为一次基础表达式布局生成显示值提供器。整个声明必须匹配，不能从未知脚本中截取片段。</summary>
    /// <param name="report">已导入的模型，只读取字典、事件和原生声明。</param>
    /// <param name="cancellationToken">本次准备的取消令牌，分类扫描时继续检查。</param>
    /// <returns>返回当前行的最终文字、布尔值或空引用。无可用规则时不安装提供器。</returns>
    /// <exception cref="OperationCanceledException">本次准备被取消。</exception>
    public static Func<ReportComponent, ReportExecutionContext, object?>? Create(ReportDocument report,
        CancellationToken cancellationToken = default)
        => CreateCore(report, null, cancellationToken);

    /// <summary>为设计器已授权的临时数据校验复选框事件。只允许启用对象表中实际存在的直接列补充旧字典。</summary>
    /// <param name="report">当前模板，不向其写入新字段。</param>
    /// <param name="preview">本轮宿主显式提供并已解析的预览上下文。</param>
    /// <returns>按行求值的只读显示规则。任一声明不匹配时返回空引用。</returns>
    public static Func<ReportComponent, ReportExecutionContext, object?>? CreateForPreview(
        ReportDocument report, ReportExecutionContext preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return CreateCore(report, preview, default);
    }

    /// <summary>对完整脚本执行相同的词法与事件校验，普通运行时严格依照模板字典。</summary>
    /// <param name="report">包含脚本和事件绑定的模板。</param>
    /// <param name="preview">仅显式预览会话传入表结构，普通运行时为空。</param>
    /// <param name="cancellationToken">本次准备的取消令牌。</param>
    /// <returns>校验通过时返回绑定结果，其他情况返回空引用。</returns>
    private static Func<ReportComponent, ReportExecutionContext, object?>? CreateCore(
        ReportDocument report, ReportExecutionContext? preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(report.ScriptCode) || !string.IsNullOrWhiteSpace(report.StartReportEvent)
            || !string.IsNullOrWhiteSpace(report.FinishReportEvent)) return null;
        var tokens = DisplayRuleTokens.Read(report.ScriptCode, cancellationToken);
        if (tokens is null || !ReadHeader(tokens)) return null;
        NativeDisplayRules rules = new(report, cancellationToken);
        if (!rules.ReadMethods(tokens, report, preview, cancellationToken) || rules._bindings.Count == 0) return null;
        var bindings = rules._bindings;
        return (component, context) => bindings.TryGetValue(component, out var read) ? read(context) : null;
    }

    /// <summary>只允许普通导入及已知的 ArtsReport、旧 FRX 报表类声明，导入名称不用于加载程序集。</summary>
    /// <param name="tokens">起始位置为原文首个有效记号。</param>
    /// <returns>是否进入唯一的原生报表类。</returns>
    internal static bool ReadHeader(DisplayRuleTokens tokens)
    {
        while (tokens.Take("using"))
        {
            if (!tokens.QualifiedName() || !tokens.Take(";")) return false;
        }
        var name = new System.Text.StringBuilder();
        return tokens.Take("namespace") && tokens.QualifiedName(name)
            && NativeReportScriptAdapter.IsReportNamespace(name.ToString())
            && tokens.Take("{", "public", "class", NativeReportScriptAdapter.ScriptClass, "{");
    }

    /// <summary>限定同步事件签名与三类只读语义，拒绝重载、类初始化、额外语句和不完整的声明。</summary>
    /// <param name="tokens">报表类内的声明记号。</param>
    /// <param name="report">提供已启用的字段定义。</param>
    /// <param name="preview">已解析的临时对象表，只有复选框字段校验可用。</param>
    /// <param name="cancellationToken">传给只读分类汇总。</param>
    /// <returns>唯一类和命名空间完整闭合且无剩余内容时返回真。</returns>
    private bool ReadMethods(DisplayRuleTokens tokens, ReportDocument report, ReportExecutionContext? preview, CancellationToken cancellationToken)
    {
        string? helper = null;
        while (!tokens.Take("}", "}"))
        {
            tokens.Take("private");
            if (tokens.Take("decimal"))
            {
                if (helper is not null || !NamedTotalRule.ReadHelper(tokens, out helper) || !_methods.Add(helper)) return false;
                continue;
            }
            if (!tokens.Take("void") || !tokens.Identifier(out string method) || !_methods.Add(method)
                || !tokens.Take("(", "object") || !tokens.Identifier(out string sender) || !tokens.Take(",", "EventArgs")
                || !tokens.Identifier(out string args) || args == sender || !tokens.Take(")", "{")) return false;

            bool matched = tokens.Take("decimal")
                ? helper is not null && NamedTotalRule.Read(tokens, this, method, helper)
                : tokens.Take("string")
                    ? CategorySubtotalRule.Read(tokens, report, sender, cancellationToken, out var read) && BindSender(method, read)
                    : CheckBoxRule.Read(tokens, report, this, method, preview);
            if (!matched || !tokens.Take("}")) return false;
        }
        return tokens.AtEnd;
    }

    /// <summary>核对表名和单个字段名，限定为模板已启用的字典字段，禁止把路径当作表达式重新求值。</summary>
    /// <param name="report">当前模板字典。</param>
    /// <param name="path">原生表名限定的字段路径。</param>
    /// <param name="table">解析出的表名。</param>
    /// <param name="column">解析出的列名。</param>
    /// <param name="preview">复选框可选的显式预览上下文，不能覆盖字典中的禁用标记。</param>
    /// <returns>字典已声明该直接字段，或显式会话确实提供了该列。</returns>
    internal static bool SplitColumn(ReportDocument report, string path, out string table, out string column,
        ReportExecutionContext? preview = null)
    {
        table = column = "";
        int dot = path.IndexOf('.');
        if (dot <= 0 || dot == path.Length - 1 || dot != path.LastIndexOf('.')) return false;
        table = path[..dot];
        string field = column = path[(dot + 1)..];
        if (report.FindDataSource(table) is not { Enabled: true } source) return false;
        if (source.Fields.Exists(item => item.Enabled && string.Equals(item.Name, field, StringComparison.OrdinalIgnoreCase))) return true;
        // 旧 FRX 的字段清单可能早于宿主注册的列。只认同一表内的原名，不猜别名或相似名称。
        return preview is not null && source.Kind == ReportDataSourceKind.Object
            && !source.Fields.Exists(item => string.Equals(item.Name, field, StringComparison.OrdinalIgnoreCase))
            && preview.TryGetTable(table, out var data) && data is not null
            && data.Rows.Exists(row => row.TryGet(field, out _));
    }

    /// <summary>按当前区域读取基础值。不能借模板中的取值语句调用宿主自定义对象的转换方法。</summary>
    /// <param name="value">已授权表中的单元格值。</param>
    /// <returns>字符串或基础值的文本，空值和非标量对象返回空串。</returns>
    internal static string CellText(object? value) => value switch
    {
        string text => text,
        bool or char or byte or sbyte or short or ushort or int or uint or long or ulong or decimal or float or double
            => Convert.ToString(value, CultureInfo.CurrentCulture) ?? "",
        _ => "",
    };

    /// <summary>按唯一对象名和事件名绑定规则。显示规则不能启用隐藏对象、绕过禁算文本或覆盖其他字段的表达式。</summary>
    /// <typeparam name="T">规则要求的目标组件类型。</typeparam>
    /// <param name="target">赋值语句中的对象名。</param>
    /// <param name="method">该对象绑定的事件处理器。</param>
    /// <param name="read">只从本次执行上下文读取显示值的产品函数。</param>
    /// <param name="checkField">直接比较的限定字段。只有同源取数事件可以细化已声明的数据列。</param>
    /// <returns>绑定冲突、重复赋值或对象缺失时整组不采用。</returns>
    internal bool Bind<T>(string target, string method, Func<ReportExecutionContext, object> read, string? checkField = null)
        where T : ReportComponent
    {
        if (_targets.GetValueOrDefault(target) is not T component || !component.IsVisible
            || component is TextObject { AllowExpressions: false }) return false;
        bool afterData = component is CheckBoxObject && checkField is not null
            && component.ScriptEvents.Exists(item => item.EventName == "AfterData" && item.Code == method);
        if (component is CheckBoxObject check && !string.IsNullOrWhiteSpace(check.Expression)
            && (!afterData || (check.Expression != checkField && check.Expression != $"[{checkField}]"))) return false;
        return (afterData || component.ScriptEvents.Exists(item => item.EventName == "BeforePrint" && item.Code == method))
            && component.ScriptEvents.TrueForAll(item => item.EventName is not ("BeforePrint" or "AfterData" or "AfterPrint") || item.Code == method)
            && _bindings.TryAdd(component, read);
    }

    /// <summary>针对使用 sender 的文本规则，只绑定明确订阅该事件的文本对象。</summary>
    /// <param name="method">只读小计处理器名。</param>
    /// <param name="read">从已解析表读取的分类显示值。</param>
    /// <returns>没有有效订阅者或存在竞争绑定时返回假。</returns>
    private bool BindSender(string method, Func<ReportExecutionContext, object> read)
    {
        int before = _bindings.Count;
        foreach (var target in _targets.Values.OfType<TextObject>())
        {
            if (target.ScriptEvents.Exists(item => item.EventName == "BeforePrint" && item.Code == method)
                && !Bind<TextObject>(target.Name, method, read)) return false;
        }
        return _bindings.Count > before;
    }
}
