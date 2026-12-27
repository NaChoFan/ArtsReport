using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>识别原生数据带内由标量控制的文字颜色和装饰线显隐。只消费完整声明，绝不编译或执行模板代码。</summary>
public sealed class NativeRowAppearanceRules
{
    private readonly Dictionary<ReportComponent, Func<ReportExecutionContext, (string? Foreground, bool? LineVisible)>> _bindings = [];
    private readonly Dictionary<string, ReportBand?> _owners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ReportComponent?> _components = new(StringComparer.Ordinal);

    /// <summary>索引数据带直接组件所属的行。重名组件不绑定，容器、表格和子报表不共享外层事件目标。</summary>
    /// <param name="report">当前模板模型，准备期间只读。</param>
    /// <param name="cancellationToken">扫描较大报表时的取消令牌。</param>
    private NativeRowAppearanceRules(ReportDocument report, CancellationToken cancellationToken)
    {
        foreach (var band in report.Pages.SelectMany(page => page.Bands))
        foreach (var component in band.Components)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_components.TryAdd(component.Name, component)) _components[component.Name] = null;
            if (band.Kind != ReportBandKind.Data || !band.Visible) continue;
            foreach (var binding in component.ScriptEvents.Where(item => item.EventName == "BeforePrint"))
            {
                if (!_owners.TryAdd(binding.Code, band) && _owners[binding.Code] != band) _owners[binding.Code] = null;
            }
        }
    }

    /// <summary>静态核对当前报表类中的全部声明。只允许直接数据字段和常量外观，不接受额外调用、重名处理器或未完成分支。</summary>
    /// <param name="report">包含原生脚本原文和字典定义的模板。</param>
    /// <param name="cancellationToken">本次准备的取消令牌。</param>
    /// <returns>按组件实例和当前行返回前景色或线条显隐的读取器，未知声明返回空。</returns>
    public static Func<ReportComponent, ReportExecutionContext, (string? Foreground, bool? LineVisible)>? Create(
        ReportDocument report, CancellationToken cancellationToken = default) => Create(report, cancellationToken, out _);

    /// <summary>一次解析行外观和可选图片声明，只有整份声明通过后才允许集成层绑定图片。</summary>
    /// <param name="report">本次准备的模板。</param>
    /// <param name="cancellationToken">扫描模板时的取消令牌。</param>
    /// <param name="images">完整的图片字典声明，缺失或存在未知操作时为空。</param>
    /// <returns>逐行文字和线条读取器。纯图片声明无需安装外观读取器。</returns>
    internal static Func<ReportComponent, ReportExecutionContext, (string? Foreground, bool? LineVisible)>? Create(
        ReportDocument report, CancellationToken cancellationToken, out ImageCacheDeclaration? images)
    {
        images = null;
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(report.ScriptCode) || !string.IsNullOrWhiteSpace(report.StartReportEvent)
            || !string.IsNullOrWhiteSpace(report.FinishReportEvent)
            || !(report.ScriptCode.Contains("TextColor", StringComparison.Ordinal)
                || report.ScriptCode.Contains("Visible", StringComparison.Ordinal))) return null;
        var tokens = DisplayRuleTokens.Read(report.ScriptCode, cancellationToken);
        if (tokens is null || !NativeDisplayRules.ReadHeader(tokens)) return null;
        var rules = new NativeRowAppearanceRules(report, cancellationToken);
        if (!rules.ReadMethods(tokens, report, cancellationToken, out var declaration)) return null;
        images = declaration;
        if (rules._bindings.Count == 0) return null;
        var bindings = rules._bindings;
        return (component, context) => bindings.TryGetValue(component, out var read) ? read(context) : default;
    }

    /// <summary>整组识别同步事件，只接受固定的只读行规则和完全匹配的图片字典声明。</summary>
    /// <param name="t">已经消费报表声明头的词法记号。</param>
    /// <param name="report">本次准备的模板，用于核对字典字段和绑定。</param>
    /// <param name="cancellationToken">匹配各事件时的取消令牌。</param>
    /// <param name="images">可选的图片声明，只有成功返回时才可采用。</param>
    /// <returns>命名空间和类完整闭合且无尾随内容才为真。</returns>
    private bool ReadMethods(DisplayRuleTokens t, ReportDocument report, CancellationToken cancellationToken,
        out ImageCacheDeclaration? images)
    {
        var methods = new HashSet<string>(StringComparer.Ordinal);
        if (!ImageCacheDeclaration.ReadOptional(t, methods, out images)) return false;
        while (t.Take("private", "void"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!t.Identifier(out string method) || !methods.Add(method)
                || !t.Take("(", "object") || !t.Identifier(out string sender) || !t.Take(",", "EventArgs")
                || !t.Identifier(out string args) || args == sender || !t.Take(")", "{")
                || _owners.GetValueOrDefault(method) is not { } owner) return false;
            bool matched = t.Take("try", "{") ? ReadColors(t, report, owner, method) : ReadLine(t, report, owner, method);
            if (!matched || !t.Take("}")) return false;
        }
        return t.Take("}", "}") && t.AtEnd;
    }

    /// <summary>核对整数转换和三条完整赋色路径。赋值可覆盖同一行中未直接订阅的文字，但不能改写其他行或改变任何文字内容。</summary>
    /// <param name="t">位于异常保护块开头的记号流。</param>
    /// <param name="report">核对可用列的字典。</param>
    /// <param name="band">唯一订阅该事件的数据带。</param>
    /// <param name="method">颜色处理器名。</param>
    /// <returns>绑定完当前行的所有目标时为真。</returns>
    private bool ReadColors(DisplayRuleTokens t, ReportDocument report, ReportBand band, string method)
    {
        if (!t.Take("int") || !t.Identifier(out var flag) || !t.Take("=", "0", ";")
            || !t.Column(out var raw, out var path) || raw == flag
            || !NativeDisplayRules.SplitColumn(report, path, out var table, out var column) || table != band.DataSourceName
            || !t.Take("if", "(", raw, "!=", "null", ")", "{", "int", ".", "TryParse", "(", raw,
                ".", "ToString", "(", ")", ",", "out", flag, ")", ";", "}", "if", "(", flag, "==", "0", ")")
            || !ReadPalette(t, out var zero) || !t.Take("else", "if", "(", flag, "==", "1", ")")
            || !ReadPalette(t, out var one) || !t.Take("else") || !ReadPalette(t, out var other)
            || !t.Take("}", "catch")) return false;
        if (t.Take("(") && (!t.Take("Exception") || !t.Identifier(out _) || !t.Take(")"))) return false;
        if (!ReadPalette(t, out var error) || zero.Count != one.Count || zero.Count != other.Count
            || error.Keys.Any(key => !zero.ContainsKey(key))) return false;

        bool subscribed = false;
        foreach (var (name, normal) in zero)
        {
            if (!one.TryGetValue(name, out var selected) || !other.TryGetValue(name, out var fallback)
                || _components.GetValueOrDefault(name) is not TextObject { IsVisible: true, AllowExpressions: true } text
                || !band.Components.Contains(text)) return false;
            subscribed |= text.ScriptEvents.Exists(binding => binding.EventName == "BeforePrint" && binding.Code == method);
            if (!_bindings.TryAdd(text, context =>
            {
                if (context.CurrentDataSourceName != table || context.CurrentRow is null) return default;
                int.TryParse(NativeDisplayRules.CellText(context.CurrentRow.Get(column)), out int value);
                return (value switch { 0 => normal, 1 => selected, _ => fallback }, null);
            })) return false;
        }
        return subscribed;
    }

    /// <summary>按对象名记录每个分支的固定前景色。只允许黑色和浅灰色，拒绝属性链、动态颜色和重复赋值。</summary>
    /// <param name="t">位于赋色块左括号前的记号流。</param>
    /// <param name="colors">以直接组件名索引的不透明 RGB 颜色。</param>
    /// <returns>完整读取至少一项固定赋值时为真。</returns>
    private static bool ReadPalette(DisplayRuleTokens t, out Dictionary<string, string> colors)
    {
        colors = new(StringComparer.Ordinal);
        if (!t.Take("{")) return false;
        while (!t.Take("}"))
        {
            if (!t.Identifier(out var target) || !t.Take(".", "TextColor", "=", "Color", ".")) return false;
            string? color = t.Take("Black") ? "#000000" : t.Take("LightGray") ? "#D3D3D3" : null;
            if (color is null || !t.Take(";") || !colors.TryAdd(target, color)) return false;
        }
        return colors.Count > 0;
    }

    /// <summary>识别先隐藏再按整型或布尔值显示的装饰线。只访问当前行标量，未声明的数据表沿用事件的默认隐藏结果。</summary>
    /// <param name="t">位于初始隐藏赋值前的记号流。</param>
    /// <param name="report">核对字段可读性的字典。</param>
    /// <param name="band">唯一的订阅数据带。</param>
    /// <param name="method">线条自身的事件名。</param>
    /// <returns>无交互、可见性和输出权限冲突时为真。</returns>
    private bool ReadLine(DisplayRuleTokens t, ReportDocument report, ReportBand band, string method)
    {
        if (!t.Identifier(out var target) || !t.Take(".", "Visible", "=", "false", ";", "try", "{")
            || !t.Column(out var raw, out var path) || !t.Take("if", "(", raw, "!=", "null", ")", "{")) return false;
        bool integer = t.Take("int");
        if ((!integer && !t.Take("bool")) || !t.Identifier(out var flag) || flag == raw
            || (integer && !t.Take("=", "0"))
            || !t.Take(";", "if", "(", integer ? "int" : "bool", ".", "TryParse", "(", raw, ".", "ToString",
                "(", ")", ",", "out", flag, ")", "&&", flag, "==", integer ? "1" : "true", ")", "{",
                target, ".", "Visible", "=", "true", ";", "}", "}", "}", "catch", "{", target, ".", "Visible", "=", "false", ";", "}"))
            return false;
        if (_components.GetValueOrDefault(target) is not LineObject line || !band.Components.Contains(line)
            || !line.ScriptEvents.Exists(binding => binding.EventName == "BeforePrint" && binding.Code == method)
            || line.ScriptEvents.Exists(binding => binding.Code != method)
            || line.Hyperlink is not null || !string.IsNullOrEmpty(line.Bookmark) || !string.IsNullOrEmpty(line.OutlineExpression)
            || !string.IsNullOrEmpty(line.VisibleExpression) || line.ConditionalFormats.Count != 0) return false;
        bool declared = NativeDisplayRules.SplitColumn(report, path, out var table, out var column);
        if (declared ? table != band.DataSourceName : table.Length == 0 || report.FindDataSource(table) is not null) return false;
        return _bindings.TryAdd(line, context =>
        {
            if (!declared || context.CurrentDataSourceName != table || context.CurrentRow is null) return (null, false);
            string value = NativeDisplayRules.CellText(context.CurrentRow.Get(column));
            return (null, integer ? int.TryParse(value, out int number) && number == 1 : bool.TryParse(value, out bool show) && show);
        });
    }
}
