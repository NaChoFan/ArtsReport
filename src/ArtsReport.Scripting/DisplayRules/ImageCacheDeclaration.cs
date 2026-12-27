using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>
/// 只提取完整图片字典声明中的字段和事件名。模板中的静态字典、方法和文件位置均不执行。
/// </summary>
internal sealed class ImageCacheDeclaration
{
    private string _loader = "", _clear = "", _table = "", _keyField = "", _imageField = "";
    private readonly Dictionary<string, (string Name, string Key)> _pictures = new(StringComparer.Ordinal);

    /// <summary>仅对唯一数据带内的空图片框建立本次准备的读取器。事件或列有冲突时放弃整组图片，不影响独立的文字和线条。</summary>
    /// <param name="report">用于确认数据带和已启用列的当前模板。</param>
    /// <param name="context">已解析的本次内存表，不初始化数据源。</param>
    /// <param name="normalize">宿主的内嵌位图校验器，无效输入返回空串。</param>
    /// <param name="cancellationToken">遍历订阅与字典行时检查的准备取消令牌。</param>
    /// <returns>未绑定的组件返回空引用，绑定后无匹配图片返回空串。</returns>
    internal Func<ReportComponent, ReportExecutionContext, object?>? Bind(ReportDocument report, ReportExecutionContext context,
        Func<object, string> normalize, CancellationToken cancellationToken)
    {
        if (!NativeDisplayRules.SplitColumn(report, _keyField, out var keys, out var keyColumn) || keys != _table
            || !NativeDisplayRules.SplitColumn(report, _imageField, out var images, out var imageColumn) || images != _table
            || !context.TryGetTable(_table, out var table) || table is null) return null;
        var bands = report.Pages.SelectMany(page => page.Bands)
            .Where(b => b.BeforePrintEvent == _loader || b.BeforePrintEvent == _clear || _pictures.ContainsKey(b.BeforePrintEvent))
            .Take(2).ToArray();
        if (bands is not [{ Kind: ReportBandKind.Data, Visible: true, DataSourceName: { } detail } band]
            || band.BeforePrintEvent != _loader || string.Equals(detail, _table, StringComparison.OrdinalIgnoreCase)) return null;

        Dictionary<ReportComponent, (string Name, string Key)> targets = [];
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in NativeDisplayRules.EnumerateComponents(report, cancellationToken))
        {
            if (!names.Add(component.Name)) duplicates.Add(component.Name);
            foreach (var binding in component.ScriptEvents)
            {
                if (binding.Code == _loader || binding.Code == _clear) return null;
                if (!_pictures.TryGetValue(binding.Code, out var paths)) continue;
                if (binding.EventName != "BeforePrint" || !bound.Add(binding.Code)
                    || component is not PictureObject { IsVisible: true, SourceKind: PictureSourceKind.Path } picture
                    || !band.Components.Contains(picture) || picture.ScriptEvents.Count != 1 || string.IsNullOrWhiteSpace(picture.Name)
                    || !string.IsNullOrEmpty(picture.Source) || !string.IsNullOrEmpty(picture.ImageSourceExpression)
                    || !NativeDisplayRules.SplitColumn(report, paths.Name, out var nameTable, out var name) || nameTable != detail
                    || !NativeDisplayRules.SplitColumn(report, paths.Key, out var keyTable, out var key) || keyTable != detail)
                    return null;
                targets.Add(picture, (name, key));
            }
        }
        if (bound.Count != _pictures.Count || targets.Keys.Any(p => duplicates.Contains(p.Name))) return null;

        // 与声明的非空检查一致。首条非空值即占用该键，即便解码失败也不能改用后续图片。
        var index = new Dictionary<string, Lazy<string>>(StringComparer.Ordinal);
        foreach (var row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string key = NativeDisplayRules.CellText(row.Get(keyColumn)).Trim();
            if (key.Length == 0 || index.ContainsKey(key)) continue;
            object? value = row.Get(imageColumn);
            if (value is null or DBNull or "" or byte[] { Length: 0 } or ReadOnlyMemory<byte> { IsEmpty: true }) continue;
            index.Add(key, new Lazy<string>(() => normalize(value)));
        }
        return (component, execution) =>
        {
            if (!targets.TryGetValue(component, out var fields)) return null;
            if (execution.CurrentDataSourceName != detail || execution.CurrentRow is not { } row
                || string.IsNullOrWhiteSpace(NativeDisplayRules.CellText(row.Get(fields.Name)))) return "";
            string key = NativeDisplayRules.CellText(row.Get(fields.Key)).Trim();
            return index.TryGetValue(key, out var image) ? image.Value : "";
        };
    }

    /// <summary>遇到静态字典时，必须完整匹配单个声明、填充方法、图片占位方法和清空方法，不能跳过任意方法体。</summary>
    /// <param name="t">原生报表类起点的词法记号。</param>
    /// <param name="methods">当前类中已经使用过的唯一方法名。</param>
    /// <param name="declaration">仅在完整读到清空方法后给出声明，后续还须校验类尾和订阅。</param>
    /// <returns>没有缓存声明或声明完整匹配且不含其他操作时为真。</returns>
    internal static bool ReadOptional(DisplayRuleTokens t, HashSet<string> methods, out ImageCacheDeclaration? declaration)
    {
        declaration = null;
        if (!t.Take("private", "static")) return true;
        var result = new ImageCacheDeclaration();
        if (!t.Take("Dictionary", "<", "string", ",", "string", ">") || !t.Identifier(out string cache)
            || !methods.Add(cache) || cache == "Report"
            || !t.Take("=", "new", "Dictionary", "<", "string", ",", "string", ">", "(", ")", ";")
            || !ReadHeader(t, methods, out result._loader, out var loader) || !result.ReadLoader(t, cache, loader)) return false;
        while (ReadHeader(t, methods, out var method, out var parameters))
        {
            if (t.Take(cache, ".", "Clear", "(", ")", ";", "}"))
            {
                if (result._pictures.Count == 0 || parameters.Sender == cache || parameters.Args == cache) return false;
                result._clear = method;
                declaration = result;
                return true;
            }
            if (!result.ReadPicture(t, parameters, cache, method)) return false;
        }
        return false;
    }

    /// <summary>核对只包含两个事件形参的普通私有方法。</summary>
    /// <param name="t">方法声明前的记号流。</param>
    /// <param name="methods">用于排除重复声明的方法名。</param>
    /// <param name="name">用于匹配事件订阅的处理器名称。</param>
    /// <param name="parameters">形参不能被局部变量重定义或遮蔽字典。</param>
    /// <returns>签名有效时返回真。</returns>
    private static bool ReadHeader(DisplayRuleTokens t, HashSet<string> methods, out string name,
        out (string Sender, string Args) parameters)
    {
        name = "";
        parameters = default;
        return t.Take("private", "void") && t.Identifier(out name) && methods.Add(name)
            && t.Take("(", "object") && t.Identifier(out parameters.Sender) && t.Take(",", "EventArgs")
            && t.Identifier(out parameters.Args) && parameters.Args != parameters.Sender && t.Take(")", "{");
    }

    /// <summary>只验证字典填充逻辑的固定记号及数据源限定名，不执行循环或读取字段。</summary>
    /// <param name="t">填充方法内的记号流。</param>
    /// <param name="cache">已核对的字典标识符。</param>
    /// <param name="parameters">用于核对局部名称的事件形参。</param>
    /// <returns>没有额外写入、函数调用或任意表达式时返回真。</returns>
    private bool ReadLoader(DisplayRuleTokens t, string cache, (string Sender, string Args) parameters) =>
        t.Take("if", "(", cache, ".", "Count", "==", "0", ")", "{", "DataSourceBase") && t.Identifier(out var source)
        && t.Take("=", "Report", ".", "GetDataSource", "(") && t.Literal(out _table)
        && t.Take(")", ";", source, ".", "Init", "(", ")", ";", "while", "(", source, ".", "HasMoreRows", ")", "{")
        && t.Column(out var rawKey, out _keyField) && t.Column(out var rawImage, out _imageField)
        && _keyField.StartsWith(_table + ".", StringComparison.Ordinal) && _imageField.StartsWith(_table + ".", StringComparison.Ordinal)
        && ReadString(t, rawKey, true, out var key) && ReadString(t, rawImage, false, out var image)
        && UniqueNames(cache, parameters.Sender, parameters.Args, source, rawKey, rawImage, key, image)
        && t.Take("if", "(", key, "!=", "\"\"", "&&", image, "!=", "\"\"", "&&", "!", cache, ".", "ContainsKey", "(", key,
            ")", ")", "{", cache, ".", "Add", "(", key, ",", image, ")", ";", "}", source, ".", "Next", "(", ")", ";", "}", "}", "}");

    /// <summary>核对按姓名显隐、按编号查询的完整语句，保存两个字段与发送者方法的对应关系。</summary>
    /// <param name="t">占位图事件内的记号流。</param>
    /// <param name="parameters">声明中的事件发送者和参数。</param>
    /// <param name="cache">已经核对的字典名。</param>
    /// <param name="method">唯一的图片事件方法名。</param>
    /// <returns>图片操作只作用于当前发送者且没有额外指令时为真。</returns>
    private bool ReadPicture(DisplayRuleTokens t, (string Sender, string Args) parameters, string cache, string method) =>
        t.Take("PictureObject") && t.Identifier(out var picture)
        && t.Take("=", parameters.Sender, "as", "PictureObject", ";", "if", "(", picture, "==", "null", ")", "return", ";")
        && t.Column(out var rawName, out var namePath) && ReadString(t, rawName, true, out var name)
        && t.Take("if", "(", name, "==", "\"\"", ")", "{", picture, ".", "Visible", "=", "false", ";",
            picture, ".", "ImageLocation", "=", "\"\"", ";", "return", ";", "}", picture, ".", "Visible", "=", "true", ";",
            picture, ".", "ImageLocation", "=", "\"\"", ";")
        && t.Column(out var rawKey, out var keyPath) && ReadString(t, rawKey, true, out var key)
        && UniqueNames(cache, parameters.Sender, parameters.Args, picture, rawName, name, rawKey, key)
        && t.Take("if", "(", key, "!=", "\"\"", "&&", cache, ".", "ContainsKey", "(", key, ")", ")", "{",
            picture, ".", "ImageLocation", "=", cache, "[", key, "]", ";", "}", "}")
        && _pictures.TryAdd(method, (namePath, keyPath));

    /// <summary>拒绝遮蔽报表、字典或复用局部名的声明，避免把同名变量解释成不同的读取目标。</summary>
    /// <param name="names">同一方法引用的字典、形参和局部名称。</param>
    /// <returns>全部名称互异且未遮蔽报表时为真。</returns>
    private static bool UniqueNames(params string[] names) =>
        !names.Contains("Report") && names.Distinct(StringComparer.Ordinal).Count() == names.Length;

    /// <summary>识别空值转空串的固定声明，不调用任何对象的方法。</summary>
    /// <param name="t">局部字符串声明起点。</param>
    /// <param name="raw">前一条读取字段的局部标识符。</param>
    /// <param name="trim">该字段是否必须包含去除两端空白的语法。</param>
    /// <param name="name">声明的字符串标识符。</param>
    /// <returns>整个赋值声明是否符合限定语法。</returns>
    private static bool ReadString(DisplayRuleTokens t, string raw, bool trim, out string name)
    {
        name = "";
        return t.Take("string") && t.Identifier(out name) && name != raw
            && t.Take("=", "(", raw, "==", "null", ")", "?", "\"\"", ":", raw, ".", "ToString", "(", ")")
            && (!trim || t.Take(".", "Trim", "(", ")")) && t.Take(";");
    }
}
