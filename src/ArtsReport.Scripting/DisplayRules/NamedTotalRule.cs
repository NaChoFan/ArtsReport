using System.Globalization;
using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>识别以零兜底的命名汇总读取及正数显示。汇总范围、累计和重置仍完全由布局引擎控制。</summary>
internal static class NamedTotalRule
{
    /// <summary>确认辅助方法只读取传入名称对应的汇总，空值和转换失败都返回零。</summary>
    /// <param name="tokens">紧随 decimal 返回类型的声明。</param>
    /// <param name="helper">可用于后续声明的唯一辅助方法名。</param>
    /// <returns>方法体完整匹配时返回真，禁止按方法名猜测语义。</returns>
    internal static bool ReadHelper(DisplayRuleTokens tokens, out string helper)
    {
        return tokens.Identifier(out helper) && tokens.Take("(", "string") && tokens.Identifier(out string name)
            && tokens.Take(")", "{", "try", "{", "object") && tokens.Identifier(out string value) && name != value
            && tokens.Take("=", "Report", ".", "GetTotalValue", "(", name, ")", ";",
                "return", value, "==", "null", "?", "0", ":", "(", "decimal", ")", value, ";", "}",
                "catch", "{", "return", "0", ";", "}", "}");
    }

    /// <summary>将局部变量与其命名汇总一一对应，并校验条件与格式化使用同一个变量。</summary>
    /// <param name="tokens">首个 decimal 类型之后的声明。</param>
    /// <param name="rules">本次准备的显示规则集合。</param>
    /// <param name="method">当前显示处理器名。</param>
    /// <param name="helper">已核对方法体的读取器名称。</param>
    /// <returns>所有目标均可唯一绑定且没有未消费的金额声明时返回真。</returns>
    internal static bool Read(DisplayRuleTokens tokens, NativeDisplayRules rules, string method, string helper)
    {
        Dictionary<string, string> totals = new(StringComparer.Ordinal);
        do
        {
            if (!tokens.Identifier(out string variable) || !tokens.Take("=", helper, "(")
                || !tokens.Literal(out string name) || string.IsNullOrWhiteSpace(name) || !tokens.Take(")", ";")
                || !totals.TryAdd(variable, name)) return false;
        }
        while (tokens.Take("decimal"));

        while (totals.Count > 0)
        {
            if (!tokens.Identifier(out string target) || !tokens.Take(".", "Text", "=")
                || !tokens.Identifier(out string variable) || !totals.Remove(variable, out string? name)
                || !tokens.Take(">", "0", "?", variable, ".", "ToString", "(", "\"0.00\"", ")", ":", "\"\"", ";")
                || !rules.Bind<TextObject>(target, method, context =>
                    context.GetTotalValue(name) is decimal value && value > 0 ? value.ToString("0.00", CultureInfo.CurrentCulture) : ""))
                return false;
        }
        return true;
    }
}
