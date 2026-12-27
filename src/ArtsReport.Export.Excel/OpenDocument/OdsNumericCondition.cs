using System.Globalization;

namespace ArtsReport.Export.Excel.OpenDocument;

/// <summary>只把Excel比较操作符和有限数值常量规范成ODF条件，不接受公式、脚本或任意表达式。</summary>
internal static class OdsNumericCondition
{
    /// <summary>解析单个首部方括号的内容，沿用Excel/Calc的空格处理和不变区域数字。</summary>
    /// <param name="code">不含方括号的操作符与常量。</param>
    /// <param name="expression">成功时为规范value()条件；失败时为null。</param>
    /// <returns>是否为明确支持的有限数值比较。</returns>
    internal static bool TryParse(string code, out string? expression)
    {
        expression = null; string value = code.Replace(" ", "", StringComparison.Ordinal);
        if (value.Length < 2) return false;
        int length = value.StartsWith(">=", StringComparison.Ordinal) || value.StartsWith("<=", StringComparison.Ordinal) || value.StartsWith("<>", StringComparison.Ordinal) ? 2 : 1;
        string operation = value[..length];
        if (operation is not (">" or ">=" or "<" or "<=" or "=" or "<>")) return false;
        if (!double.TryParse(value.AsSpan(length), NumberStyles.Float, CultureInfo.InvariantCulture, out double limit) || !double.IsFinite(limit)) return false;
        if (limit == 0) limit = 0; // -0与0同义，规范后不让负零形成不同样式键。
        expression = "value()" + (operation == "<>" ? "!=" : operation) + limit.ToString("R", CultureInfo.InvariantCulture); return true;
    }

    /// <summary>仅编译本模块已规范的有限比较，供登记后的值语义选择复用；不接受用户公式。</summary>
    /// <param name="expression">由TryParse或完整规划器生成的value()比较。</param>
    /// <returns>可重复使用的比较及其阈值。</returns>
    internal static (Func<double, bool> Match, double Limit) Compile(string expression)
    {
        string comparison = expression["value()".Length..];
        int length = comparison.Length > 1 && comparison[1] == '=' ? 2 : 1;
        double limit = double.Parse(comparison.AsSpan(length), NumberStyles.Float, CultureInfo.InvariantCulture);
        Func<double, bool> match = comparison[..length] switch
        {
            ">" => value => value > limit, ">=" => value => value >= limit,
            "<" => value => value < limit, "<=" => value => value <= limit,
            "=" => value => value == limit, "!=" => value => value != limit,
            _ => throw new InvalidOperationException("内部条件必须先经过有限比较规范。")
        };
        return (match, limit);
    }
}
