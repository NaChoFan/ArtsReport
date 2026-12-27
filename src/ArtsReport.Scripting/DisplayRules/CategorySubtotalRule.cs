using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>将固定的只读游标形态折叠为按键查找或求和。模板不能提供循环体、数据源访问器或可执行格式。</summary>
internal sealed class CategorySubtotalRule
{
    private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
    private string _table = "";
    private string _keyColumn = "";
    private string _amountColumn = "";
    private bool _sum;
    private (ReportDataTable? Source, string? Text) _last;

    /// <summary>检查整段游标、金额解析和输出，只有语义完整时才提供产品自身的只读计算。</summary>
    /// <param name="tokens">第一个字符串类型之后的局部变量声明。</param>
    /// <param name="report">提供允许读取的表和列。</param>
    /// <param name="sender">事件第一参数，只允许通过它写入自身显示值。</param>
    /// <param name="cancellationToken">本次准备的取消令牌。</param>
    /// <param name="read">成功后用于同一次准备的只读显示函数。</param>
    /// <returns>不支持的谓词、跨表取值和额外语句都不进行转换。</returns>
    internal static bool Read(DisplayRuleTokens tokens, ReportDocument report, string sender,
        CancellationToken cancellationToken, out Func<ReportExecutionContext, object> read)
    {
        CategorySubtotalRule rule = new();
        read = context => rule.Resolve(context, cancellationToken);
        Dictionary<string, string> constants = new(StringComparer.Ordinal);
        do
        {
            if (!tokens.Identifier(out string symbol) || !tokens.Take("=") || !tokens.Literal(out string key)
                || !tokens.Take(";") || !constants.TryAdd(symbol, key)) return false;
        }
        while (tokens.Take("string"));

        return tokens.Take("decimal") && tokens.Identifier(out string amount) && tokens.Take("=", "0", ";", "DataSourceBase")
            && tokens.Identifier(out string rows) && tokens.Take("=", "Report", ".", "GetDataSource", "(")
            && tokens.Literal(out rule._table) && tokens.Take(")", ";", "if", "(", rows, "!=", "null", ")", "{",
                rows, ".", "Init", "(", ")", ";", "while", "(", rows, ".", "HasMoreRows", ")", "{")
            && rule.ReadPredicate(tokens, report, constants)
            && rule.ReadAmount(tokens, report, amount)
            && tokens.Take("}", rows, ".", "Next", "(", ")", ";", "}", "}", "TextObject")
            && tokens.Identifier(out string label)
            && tokens.Take("=", sender, "as", "TextObject", ";", "if", "(", label, "!=", "null", ")", "{",
                "if", "(", amount, "==", "0", ")", "{", label, ".", "Text", "=", "\"\"", ";", "}",
                "else", "{", label, ".", "Text", "=", amount, ".", "ToString", "(", "\"0.00\"", ")", ";", "}", "}");
    }

    /// <summary>只接受去首尾空白后的序号相等或多个相等条件的逻辑或，不把匹配常量拼为表达式。</summary>
    /// <param name="tokens">游标循环中比较字段的读取和条件。</param>
    /// <param name="report">本次模板字典。</param>
    /// <param name="constants">待匹配的分类常量，每个名称必须恰好使用一次。</param>
    /// <returns>条件完全匹配且字段属于当前表时返回真。</returns>
    private bool ReadPredicate(DisplayRuleTokens tokens, ReportDocument report, Dictionary<string, string> constants)
    {
        if (!tokens.Column(out string raw, out string path)
            || !NativeDisplayRules.SplitColumn(report, path, out string table, out _keyColumn) || table != _table
            || !tokens.Take("string") || !tokens.Identifier(out string key)
            || !tokens.Take("=", "\"\"", ";", "if", "(", raw, "!=", "null", "&&", raw, "!=", "DBNull", ".", "Value", ")", "{",
                key, "=", raw, ".", "ToString", "(", ")", ".", "Trim", "(", ")", ";", "}", "if", "(")) return false;
        do
        {
            if (!tokens.Take(key, "==") || !tokens.Identifier(out string symbol)
                || !constants.Remove(symbol, out string? value)) return false;
            _keys.Add(value);
        }
        while (tokens.Take("||"));
        return constants.Count == 0 && tokens.Take(")", "{");
    }

    /// <summary>只有匹配后无条件退出才表示首条；累加必须以十进制解析成功为前提，不能混用两种行为。</summary>
    /// <param name="tokens">条件内部的数值读取与累计语句。</param>
    /// <param name="report">本次模板字典。</param>
    /// <param name="amount">已确认从零开始的结果变量。</param>
    /// <returns>数值列与比较列同表，且累加方式明确时返回真。</returns>
    private bool ReadAmount(DisplayRuleTokens tokens, ReportDocument report, string amount)
    {
        if (!tokens.Column(out string raw, out string path)
            || !NativeDisplayRules.SplitColumn(report, path, out string table, out _amountColumn) || table != _table) return false;
        _sum = tokens.Take("decimal");
        string parsed = amount;
        if (_sum && (!tokens.Identifier(out parsed) || parsed == amount || !tokens.Take("=", "0", ";"))) return false;
        return tokens.Take("if", "(", raw, "!=", "null", "&&", raw, "!=", "DBNull", ".", "Value", ")", "{")
            && (!_sum || tokens.Take("if", "("))
            && tokens.Take("decimal", ".", "TryParse", "(", raw, ".", "ToString", "(", ")", ",", "out", parsed, ")")
            && (_sum ? tokens.Take(")", "{", amount, "+=", parsed, ";", "}", "}") : tokens.Take(";", "}", "break", ";"));
    }

    /// <summary>只扫描已解析的内存表，不移动当前行。每条规则在本次准备中至多扫描一次，分页重排复用最终文字。</summary>
    /// <param name="context">当前布局的只读数据集合。</param>
    /// <param name="cancellationToken">逐行检查的准备取消令牌。</param>
    /// <returns>零、缺失或首条无法解析时为空，负值保留符号，不使用千位分隔。</returns>
    private string Resolve(ReportExecutionContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!context.TryGetTable(_table, out var table) || table is null) return "";
        if (ReferenceEquals(table, _last.Source) && _last.Text is not null) return _last.Text;
        decimal subtotal = 0;
        foreach (ReportDataRow row in table.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_keys.Contains(NativeDisplayRules.CellText(row.Get(_keyColumn)).Trim())) continue;
            if (decimal.TryParse(NativeDisplayRules.CellText(row.Get(_amountColumn)), out decimal value))
                subtotal += value;
            // 首条空值或格式异常也终止，不能跳到后续同名记录。
            if (!_sum) break;
        }
        string display = subtotal == 0 ? "" : subtotal.ToString("0.00", CultureInfo.CurrentCulture);
        _last = (table, display);
        return display;
    }
}
