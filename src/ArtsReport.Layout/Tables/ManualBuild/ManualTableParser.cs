using System.Globalization;
using System.Text.RegularExpressions;

namespace ArtsReport.Layout.Tables.ManualBuild;

/// <summary>
/// 识别同一报表内全部已绑定的 ManualBuild 声明，转换成有限的行列投影。不解释一般 C# 语句，不编译或调用模板方法。
/// 导入和布局都检查当前脚本，编辑后不会继续套用旧规则。
/// </summary>
internal sealed class ManualTableParser
{
    // 仅接受此协议所需的标识符、十进制索引、普通无转义常量和运算符。未匹配字符不得跳过。
    private static readonly Regex Lexemes = new(
        """\s+|//[^\r\n\u0085\u2028\u2029]*|/\*(?:[^*]|\*+[^*/])*\*+/|[_\p{L}][_\p{L}0-9]*|[0-9]+|"[^"\\\r\n\u0085\u2028\u2029]*"|\+\+|\+=|\*=|==|<=|[(){}[\];,.<>=/]""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly List<string> _tokens = [];
    private ManualTablePlan _plan = new();
    private string _table = "";
    private int _position;

    /// <summary>仅在完整声明、事件名与每个打印目标均可核实时返回投影。</summary>
    /// <param name="script">原始脚本文本，最长 64 KiB 字符。</param>
    /// <param name="table">正在导入或打印的表格名。</param>
    /// <param name="handler">当前表绑定的事件方法。</param>
    /// <param name="bindings">同一文档实际绑定的所有构建目标和方法。重名、遗漏或额外方法均不接受。</param>
    /// <returns>静态投影，未知方法、缺失内容和越界声明返回空。</returns>
    internal static ManualTablePlan? Parse(string? script, string table, string handler, IEnumerable<(string Table, string Handler)> bindings)
    {
        if (string.IsNullOrWhiteSpace(script) || script.Length > 65536 || string.IsNullOrWhiteSpace(handler)) return null;
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (targets.Count >= 16 || !Identifier(binding.Table) || !Identifier(binding.Handler)
                || targets.ContainsValue(binding.Table) || !targets.TryAdd(binding.Handler, binding.Table)) return null;
        }
        if (!targets.TryGetValue(handler, out string? expected) || expected != table) return null;
        ManualTableParser parser = new();
        int end = 0;
        foreach (Match match in Lexemes.Matches(script))
        {
            if (match.Index != end || parser._tokens.Count >= 16384) return null;
            end += match.Length;
            if (!char.IsWhiteSpace(match.Value[0]) && !match.Value.StartsWith("//", StringComparison.Ordinal)
                && !match.Value.StartsWith("/*", StringComparison.Ordinal)) parser._tokens.Add(match.Value);
        }
        if (end != script.Length) return null;
        var result = parser.ReadClass(handler, targets);
        return parser._position == parser._tokens.Count ? result : null;
    }

    /// <summary>核对无别名导入、原生命名空间和全部构建方法。不能忽略其他表格的未知操作。</summary>
    /// <param name="handler">绑定方法名。</param>
    /// <param name="targets">按方法名索引的独立表格，每次匹配成功后从候选中移除。</param>
    /// <returns>完整覆盖所有绑定后才返回请求表格的投影。</returns>
    private ManualTablePlan? ReadClass(string handler, Dictionary<string, string> targets)
    {
        while (Take("using"))
        {
            if (!Name(out _)) return null;
            while (Take(".")) if (!Name(out _)) return null;
            if (!Take(";")) return null;
        }
        if (!Take("namespace", "FastReport", "{", "public", "class", "ReportScript", "{")) return null;
        if (Take("public", "int"))
        {
            if (targets.Count != 1 || !Name(out string x) || !Take(";", "public", "int") || !Name(out string y) || x == y || !Take(";")) return null;
            _plan.Counters = (x, y);
        }
        ManualTablePlan? selected = null;
        while (targets.Count > 0)
        {
            if (!Peek("private", "void") || _position + 2 >= _tokens.Count) return null;
            string method = _tokens[_position + 2];
            if (!targets.Remove(method, out string? target)) return null;
            _table = target;
            if (!Method(method) || !ReadBody() || !Take("}")) return null;
            if (method == handler) selected = _plan;
            _plan = new();
        }
        return Take("}", "}") ? selected : null;
    }

    /// <summary>每个已匹配方法只能采用一种完整的声明式构建方式。</summary>
    /// <returns>所有命令都能静态转换为行列投影时返回真。</returns>
    private bool ReadBody()
    {
        if (_plan.Counters is { } counters)
        {
            if (!ReadMultiplication(counters.Column, counters.Row)) return false;
        }
        else if (Take("int", "[", "]"))
        {
            if (!ReadIndices()) return false;
        }
        else if (!ReadData()) return false;
        return true;
    }

    /// <summary>读取一个或两个数据源声明，区分外部主带、内部嵌套主表以及按字典字段展开。</summary>
    /// <returns>数据源初始化与循环边界一致时返回真。</returns>
    private bool ReadData()
    {
        if (!Source(out string variable, out string name)) return false;
        _plan.Source = name;
        if (Peek("DataSourceBase"))
        {
            if (!Source(out string child, out string detail) || child == variable || detail == name) return false;
            if (Take(variable, ".", "Init", "(", ")", ";"))
            {
                _plan.Detail = detail;
                if (!Loop(variable) || !PrintAxis(_plan.Prefix, false) || !InitChild(child, variable)
                    || !PrintAxis(_plan.DetailHeaders, false) || !ReadLoop(child, detail)
                    || !PrintAxis(_plan.Suffix, false) || !EndLoop(variable)) return false;
                return true;
            }
            if (!InitChild(child, variable)) return false;
            _plan.Parent = name;
            _plan.Source = detail;
            variable = child;
        }
        else if (!Take(variable, ".", "Init", "(", ")", ";")) return false;

        if (Take("int")) return ReadFields(variable);
        _plan.ByColumn = Peek(_table, ".", "PrintColumn");
        if (!PrintAxis(_plan.Prefix, _plan.ByColumn)) return false;
        // 初始化后且尚未读取第一条记录时，First 与初始游标位置一致。
        Take(variable, ".", "First", "(", ")", ";");
        return ReadLoop(variable, _plan.Source) && PrintAxis(_plan.Suffix, _plan.ByColumn);
    }

    /// <summary>正文只允许一次打印、一次前移和可选的一条同源字段等值换页条件。</summary>
    /// <param name="variable">游标变量名。</param>
    /// <param name="source">明细数据源。</param>
    /// <returns>完整消费受限循环时为真。</returns>
    private bool ReadLoop(string variable, string source)
    {
        if (!Loop(variable)) return false;
        if (Take("if"))
        {
            if (!Take("(", "(", "(", "String", ")", "Report", ".", "GetColumnValue", "(")
                || !Literal(out string path) || !path.StartsWith(source + ".", StringComparison.Ordinal)
                || path.Length <= source.Length + 1 || !Take(")", ")", "==") || !Literal(out string value)
                || !Take(")", "{", _table, ".", "PageBreak", "(", ")", ";", "}")) return false;
            _plan.Break = (path[(source.Length + 1)..], value);
        }
        List<int> body = [];
        if (!PrintAxis(body, _plan.ByColumn) || body.Count != 1 || !EndLoop(variable)) return false;
        _plan.Body = body[0];
        return true;
    }

    /// <summary>读取完整行或完整列的打印对，不允许略去相反轴。</summary>
    /// <param name="indices">接收逐个打印的设计索引。</param>
    /// <param name="columns">为真时逐列展开。</param>
    /// <returns>零个或多个打印对均完整时为真。</returns>
    private bool PrintAxis(List<int> indices, bool columns)
    {
        while (Take(_table, ".", columns ? "PrintColumn" : "PrintRow", "("))
        {
            if (!Index(out int index) || !Take(")", ";", _table, ".", columns ? "PrintRows" : "PrintColumns", "(", ")", ";")) return false;
            indices.Add(index);
        }
        return true;
    }

    /// <summary>字段模式按原字典显示顺序输出字段别名和当前记录值，额外的宽度调整必须完整匹配。</summary>
    /// <param name="source">初始化后的数据源变量。</param>
    /// <returns>支持的字段循环和可选缩宽声明均有效时为真。</returns>
    private bool ReadFields(string source)
    {
        if (!Name(out string count) || count == source || !Take("=", source, ".", "Columns", ".", "Count", ";")
            || !FieldLoop(source, count, true, out string header) || !Loop(source)
            || !FieldLoop(source, count, false, out string cell) || !EndLoop(source) || header == cell) return false;
        _plan.FieldCells = (header, cell);
        if (!Take(_table, ".", "ResultTable", ".", "AfterCalcBounds", "+=", "new", "EventHandler", "(")) return true;
        _plan.FitToPage = true;
        return Name(out string callback) && Take(")", ";", "}") && Method(callback)
            && Take("TableResult") && Name(out string result) && Take("=", "sender", "as", "TableResult", ";", "float")
            && Name(out string width) && Take("=", result, ".", "Width", ";", "float") && Name(out string page)
            && Take("=", "Engine", ".", "PageWidth", ";", "if", "(", width, ">", page, ")", "{", "float")
            && Name(out string ratio) && Take("=", page, "/", width, ";", "foreach", "(", "TableColumn")
            && Name(out string column) && Take("in", result, ".", "Columns", ")", "{", column, ".", "AutoSize", "=", "false", ";")
            && Take(column, ".", "Width", "*=", ratio, ";", "}", result, ".", "CalcHeight", "(", ")", ";", "}");
    }

    /// <summary>核对单行的遍历范围、赋值来源和打印列。</summary>
    /// <param name="source">被遍历的数据源变量。</param>
    /// <param name="count">字段数量变量。</param>
    /// <param name="header">是否读取标题行。</param>
    /// <param name="cell">接收文本的模板单元格名。</param>
    /// <returns>循环完整且字段读取与行类型相符时为真。</returns>
    private bool FieldLoop(string source, string count, bool header, out string cell)
    {
        cell = "";
        if (!Take(_table, ".", "PrintRow", "(", header ? "0" : "1", ")", ";", "for", "(", "int") || !Name(out string i)
            || !Take("=", "0", ";", i, "<", count, ";", i, "++", ")", "{") || !Name(out cell) || !Take(".", "Text", "=", source)) return false;
        if (header ? !Take(".", "Columns", "[", i, "]", ".", "Alias")
            : !Take("[", source, ".", "Columns", "[", i, "]", "]", ".", "ToString", "(", ")")) return false;
        return Take(";", _table, ".", "PrintColumn", "(", "0", ")", ";", "}");
    }

    /// <summary>解析两组有序索引和相应双层 foreach，不按样本名称或固定数组判断。</summary>
    /// <returns>实际引用与声明一致时为真。</returns>
    private bool ReadIndices() =>
        ReadArray(_plan.Columns, out string columns) && Take("int", "[", "]") && ReadArray(_plan.Rows, out string rows)
        && columns != rows && Take("foreach", "(", "int") && Name(out string row)
        && Take("in", rows, ")", "{", _table, ".", "PrintRow", "(", row, ")", ";", "foreach", "(", "int")
        && Name(out string column) && column != row
        && Take("in", columns, ")", "{", _table, ".", "PrintColumn", "(", column, ")", ";", "}", "}");

    /// <summary>读取初始化列表中的全部非负整数，拒绝任何计算表达式。</summary>
    /// <param name="items">按实际顺序存放索引。</param>
    /// <param name="name">数组变量名。</param>
    /// <returns>列表非空且闭合时为真。</returns>
    private bool ReadArray(List<int> items, out string name)
    {
        if (!Name(out name) || !Take("=", "new", "int", "[", "]", "{")) return false;
        do
        {
            if (!Index(out int index)) return false;
            items.Add(index);
        } while (Take(","));
        return Take("}", ";");
    }

    /// <summary>识别两段乘法输出，横纵上界均可调整，设计格仍按事件指定的索引引用。</summary>
    /// <param name="x">列计数器名。</param>
    /// <param name="y">行计数器名。</param>
    /// <returns>两段列数一致且乘积未超过展开预算时为真。</returns>
    private bool ReadMultiplication(string x, string y)
    {
        if (!Take("for", "(", y, "=", "0", ";", y, "<", "2", ";", y, "++", ")", "{", _table, ".", "PrintRow", "(", y, ")", ";")
            || !ReadCounterColumns(x, out int cols) || !Take("for", "(", y, "=", "1", ";", y, "<=") || !Index(out int rows)
            || !Take(";", y, "++", ")", "{", _table, ".", "PrintRow", "(", "2", ")", ";")
            || !ReadCounterColumns(x, out int repeated) || repeated != cols || rows == 0 || cols == 0
            || (long)(rows + 2) * (cols + 1) > ManualTableExpansion.MaximumCells) return false;
        _plan.Rows.AddRange([0, 1]);
        _plan.Rows.AddRange(Enumerable.Repeat(2, rows));
        _plan.Columns.Add(0);
        _plan.Columns.AddRange(Enumerable.Repeat(1, cols));
        return true;
    }

    /// <summary>每段输出一个行标题，后面跟随按计数器递增的明细列。</summary>
    /// <param name="x">计数器名。</param>
    /// <param name="count">明细列数。</param>
    /// <returns>上界是常量且逐次递增时为真。</returns>
    private bool ReadCounterColumns(string x, out int count)
    {
        count = 0;
        return Take(_table, ".", "PrintColumn", "(", "0", ")", ";", "for", "(", x, "=", "1", ";", x, "<=")
            && Index(out count) && Take(";", x, "++", ")", "{", _table, ".", "PrintColumn", "(", "1", ")", ";", "}", "}");
    }

    /// <summary>读取数据源变量和原始数据字典名称，拒绝计算得出的名称。</summary>
    /// <param name="variable">脚本中的局部变量名。</param>
    /// <param name="source">绑定数据源的名称。</param>
    /// <returns>声明完整且字典名非空时为真。</returns>
    private bool Source(out string variable, out string source)
    {
        variable = source = "";
        return Take("DataSourceBase") && Name(out variable) && Take("=", "Report", ".", "GetDataSource", "(")
            && Literal(out source) && !string.IsNullOrWhiteSpace(source) && Take(")", ";");
    }

    /// <summary>仅匹配具有标准发送者和事件参数的方法入口。</summary>
    private bool Method(string handler) => Take("private", "void", handler, "(", "object", "sender", ",", "EventArgs", "e", ")", "{");

    /// <summary>从表只能以此前声明的主表作为筛选来源。</summary>
    private bool InitChild(string child, string parent) => Take(child, ".", "Init", "(", parent, ")", ";");

    /// <summary>只识别按行源剩余记录向前读取的循环入口。</summary>
    private bool Loop(string name) => Take("while", "(", name, ".", "HasMoreRows", ")", "{");

    /// <summary>每次恰好向前移动当前游标一次并结束循环。</summary>
    private bool EndLoop(string name) => Take(name, ".", "Next", "(", ")", ";", "}");

    /// <summary>读取普通标识符，不接受转义、成员链或插值。</summary>
    private bool Name(out string value)
    {
        value = _position < _tokens.Count ? _tokens[_position] : "";
        if (!Identifier(value)) return false;
        _position++;
        return true;
    }

    /// <summary>方法和表名必须使用单个未转义的标识符，不允许将任意模板属性视作词法记号。</summary>
    /// <param name="value">待校验的标识符文本。</param>
    /// <returns>首位为字母或下划线，其余字符为字母、十进制数字或下划线时为真。</returns>
    private static bool Identifier(string value) => !string.IsNullOrEmpty(value) && (value[0] == '_' || char.IsLetter(value[0]))
        && value.All(ch => ch == '_' || char.IsLetter(ch) || char.IsAsciiDigit(ch));

    /// <summary>读取单一无转义字符串常量，只作为数据或字段名使用。</summary>
    private bool Literal(out string value)
    {
        value = "";
        if (_position >= _tokens.Count || _tokens[_position][0] != '"') return false;
        value = _tokens[_position++][1..^1];
        return true;
    }

    /// <summary>将非负索引限制在展开预算内，不允许溢出整数。</summary>
    private bool Index(out int value)
    {
        value = 0;
        if (_position >= _tokens.Count || !int.TryParse(_tokens[_position], NumberStyles.None, CultureInfo.InvariantCulture, out value)
            || value > ManualTableExpansion.MaximumCells) return false;
        _position++;
        return true;
    }

    /// <summary>比对完整词法记号，失败时保持原位置供其他规则判断。</summary>
    private bool Take(params ReadOnlySpan<string> expected)
    {
        if (!Peek(expected)) return false;
        _position += expected.Length;
        return true;
    }

    /// <summary>前瞻固定记号，不消费脚本文本。</summary>
    private bool Peek(params ReadOnlySpan<string> expected)
    {
        if (expected.Length > _tokens.Count - _position) return false;
        for (int i = 0; i < expected.Length; i++)
            if (_tokens[_position + i] != expected[i]) return false;
        return true;
    }
}
