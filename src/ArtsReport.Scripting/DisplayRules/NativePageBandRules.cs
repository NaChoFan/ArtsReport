using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>
/// 从一组完整的原生声明中提取页眉子带的奇偶页选择、对应的页尾子带选择和固定条数换页。
/// 仅核对声明记号和订阅关系，不加载引用程序集，不执行事件或调用业务对象。
/// </summary>
public sealed class NativePageBandRules
{
    private readonly Dictionary<ReportBand, Func<int, bool>> _visibility = [];
    private readonly Dictionary<ReportBand, int> _pageSizes = [];

    /// <summary>创建本次准备独享的规则集，避免把局部计数器或运行时数据写入模板。</summary>
    private NativePageBandRules() { }

    /// <summary>获取按逻辑页码返回子带可见性的映射，键为本次报表中的对象实例。</summary>
    public IReadOnlyDictionary<ReportBand, Func<int, bool>> Visibility => _visibility;

    /// <summary>获取应在若干条记录后强制分页的数据带及条数，条数独立于纸张的自然分页。</summary>
    public IReadOnlyDictionary<ReportBand, int> PageSizes => _pageSizes;

    /// <summary>只识别具备唯一绑定、可读取字段及完整分支的声明，任何额外操作均使整组规则失效。</summary>
    /// <param name="report">已导入的报表定义，保留所有事件原文。</param>
    /// <param name="context">本次准备的数据上下文，只读取已启用字典列的首行标量。</param>
    /// <param name="cancellationToken">可在词法扫描与绑定阶段取消。</param>
    /// <returns>已绑定的逐页规则，未识别时返回空引用并保持原有静态布局。</returns>
    public static NativePageBandRules? Create(ReportDocument report, ReportExecutionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(report.StartReportEvent) || !string.IsNullOrWhiteSpace(report.FinishReportEvent)
            || !report.Pages.Any(p => p.Bands.Any(b => b.Kind == ReportBandKind.Child && b.BeforePrintEvent.Length > 0)))
            return null;
        var tokens = DisplayRuleTokens.Read(report.ScriptCode, cancellationToken);
        if (tokens is null || !NativeDisplayRules.ReadHeader(tokens)) return null;
        var rules = new NativePageBandRules();
        var methods = new HashSet<string>(StringComparer.Ordinal);
        while (tokens.Take("private", "void"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReadSignature(tokens, methods, out string method)) return null;
            if (tokens.Take("}")) continue;
            if (rules._visibility.Count > 0 || !rules.ReadSelection(tokens, report, context, method)) return null;
        }
        if (rules._visibility.Count == 0) return null;
        if (!tokens.Take("}", "}"))
        {
            if (!rules.ReadCounter(tokens, report, methods) || !tokens.Take("}", "}")) return null;
        }
        return tokens.AtEnd ? rules : null;
    }

    /// <summary>限制为互不重名的同步原生事件，不解析表达式参数和重载方法。</summary>
    /// <param name="tokens">方法名处的记号流。</param>
    /// <param name="methods">当前类已见的方法名集合，成功后加入本方法。</param>
    /// <param name="method">声明中的事件处理器名称。</param>
    /// <returns>是否完整消费到方法体开始位置。</returns>
    private static bool ReadSignature(DisplayRuleTokens tokens, HashSet<string> methods, out string method) =>
        tokens.Identifier(out method) && methods.Add(method)
        && tokens.Take("(", "object") && tokens.Identifier(out string sender)
        && tokens.Take(",", "EventArgs") && tokens.Identifier(out string args)
        && sender != args && tokens.Take(")", "{");

    /// <summary>核对安全的整数字段转换，以及标识为零和非零时各自的奇偶页分支。</summary>
    /// <param name="t">已越过方法开始括号的记号流。</param>
    /// <param name="report">提供字段、目标名称和事件订阅。</param>
    /// <param name="context">页向选择字段所属的已绑定内存表。</param>
    /// <param name="method">当前选择方法的名称。</param>
    /// <returns>四条路径完整赋值于同一组子带且订阅唯一时为真。</returns>
    private bool ReadSelection(DisplayRuleTokens t, ReportDocument report, ReportExecutionContext context, string method)
    {
        if (!t.Take("int") || !t.Identifier(out var page)
            || !t.Take("=", "(", "int", ")", "Report", ".", "GetVariableValue", "(")
            || !t.Literal(out var variable) || variable != "Page" || !t.Take(")", ";")
            || !t.Column(out var raw, out var path)
            || !NativeDisplayRules.SplitColumn(report, path, out var table, out var column)
            || !t.Take("int") || !t.Identifier(out var number)
            || !t.Take("=", "0", ";", "int", ".", "TryParse", "(", raw, ".", "ToString", "(", ")", ",", "out", number, ")", ";", "int")
            || !t.Identifier(out var flag) || new HashSet<string> { page, raw, number, flag }.Count != 4
            || !t.Take("=", "0", ";", "if", "(", number, "==", "0", ")", "{", flag, "=", "1", ";", "}",
                "else", "{", flag, "=", "0", ";", "}", "if", "(", flag, "==", "1", ")")
            || !ReadPair(t, page, out var firstOdd, out var firstEven) || !t.Take("else")
            || !ReadPair(t, page, out var secondOdd, out var secondEven) || !t.Take("}")
            || !firstOdd.Keys.ToHashSet().SetEquals(secondOdd.Keys)
            || !context.TryGetTable(table, out var data) || data?.Rows.FirstOrDefault() is not { } row) return false;

        int.TryParse(NativeDisplayRules.CellText(row.Get(column)), out int mode);
        ReportBand[] bands = report.Pages.SelectMany(p => p.Bands).ToArray();
        var owners = bands.Where(b => b.BeforePrintEvent == method).ToList();
        if (owners.Count != 1 || !firstOdd.ContainsKey(owners[0].Name)) return false;
        foreach (var name in firstOdd.Keys)
        {
            var targets = bands.Where(b => b.Name == name).ToList();
            if (targets.Count != 1 || targets[0].Kind != ReportBandKind.Child
                || (targets[0] != owners[0] && !string.IsNullOrEmpty(targets[0].BeforePrintEvent))) return false;
            bool odd = mode == 0 ? firstOdd[name] : secondOdd[name];
            bool even = mode == 0 ? firstEven[name] : secondEven[name];
            _visibility.Add(targets[0], n => n % 2 == 1 ? odd : even);
        }
        return true;
    }

    /// <summary>识别逻辑页奇偶判断。每条路径必须显式设置相同目标，避免假设上页状态。</summary>
    /// <param name="t">判断语句外层的记号流。</param>
    /// <param name="page">已验证来自 Page 系统变量的局部名。</param>
    /// <param name="odd">奇数页对应的子带开关。</param>
    /// <param name="even">偶数页对应的子带开关。</param>
    /// <returns>是否完整读入成对分支。</returns>
    private static bool ReadPair(DisplayRuleTokens t, string page, out Dictionary<string, bool> odd, out Dictionary<string, bool> even)
    {
        odd = new(StringComparer.Ordinal);
        even = new(StringComparer.Ordinal);
        return t.Take("{", "if", "(", "(", page, "%", "2", "==", "1", ")", "||", "(", page, "==", "1", ")", ")")
            && ReadAssignments(t, odd) && t.Take("else") && ReadAssignments(t, even)
            && t.Take("}") && odd.Keys.ToHashSet().SetEquals(even.Keys);
    }

    /// <summary>只采纳直接布尔常量赋值，拒绝重复目标、方法调用和其他属性。</summary>
    /// <param name="t">语句块开头的记号流。</param>
    /// <param name="values">接收当前路径下各子带状态。</param>
    /// <returns>是否至少有一个有效目标，且完整消费了语句块。</returns>
    private static bool ReadAssignments(DisplayRuleTokens t, Dictionary<string, bool> values)
    {
        if (!t.Take("{")) return false;
        while (!t.Take("}"))
        {
            if (!t.Identifier(out var name) || !t.Take(".", "Visible", "=")) return false;
            bool value = t.Take("true");
            if ((!value && !t.Take("false")) || !t.Take(";") || !values.TryAdd(name, value)) return false;
        }
        return values.Count > 0;
    }

    /// <summary>将完整的零起点计数、达到上限时分页并清零、最后递增的声明识别为记录间隔。</summary>
    /// <param name="t">计数器字段起点。</param>
    /// <param name="report">提供唯一的实际数据带绑定。</param>
    /// <param name="methods">排除重名事件方法的名称集合。</param>
    /// <returns>语义完整并且只有一个目标数据带时为真。</returns>
    private bool ReadCounter(DisplayRuleTokens t, ReportDocument report, HashSet<string> methods)
    {
        if (!t.Take("int") || !t.Identifier(out var counter) || !t.Take("=", "0", ";", "const", "int")
            || !t.Identifier(out var limit) || counter == limit || !t.Take("=") || !t.PositiveCount(out int rows)
            || !t.Take(";", "private", "void") || !ReadSignature(t, methods, out var method)
            || !t.Take("if", "(", counter, ">=", limit, ")", "{", "Engine", ".", "StartNewPage", "(", ")", ";",
                counter, "=", "0", ";", "}", counter, "++", ";", "}")) return false;
        var data = report.Pages.SelectMany(p => p.Bands).Where(b => b.BeforePrintEvent == method).ToList();
        return data.Count == 1 && data[0].Kind == ReportBandKind.Data && _pageSizes.TryAdd(data[0], rows);
    }
}
