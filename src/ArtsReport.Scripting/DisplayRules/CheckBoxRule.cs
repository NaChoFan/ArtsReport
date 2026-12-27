using ArtsReport.Core;

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>把同一字段驱动的复选框组转换为逐行比较。仅接受完整的条件赋值、二选一和分类选择声明。</summary>
internal static class CheckBoxRule
{
    /// <summary>核对字段获取、空值处理、可选字符清理与选择规则。不会修改模型中的可见性和勾选状态。</summary>
    /// <param name="tokens">事件方法体开头的字段声明。</param>
    /// <param name="report">用于核对字段的模板字典。</param>
    /// <param name="rules">当前准备中可用的目标集合。</param>
    /// <param name="method">待核对的事件名称。</param>
    /// <param name="preview">仅显式预览会话提供的对象数据，普通运行时为空。</param>
    /// <returns>整组语句具有相同字段来源且目标无歧义时返回真。</returns>
    internal static bool Read(DisplayRuleTokens tokens, ReportDocument report, NativeDisplayRules rules, string method,
        ReportExecutionContext? preview)
    {
        if (!tokens.Column(out string raw, out string field)
            || !NativeDisplayRules.SplitColumn(report, field, out _, out _, preview)
            || !tokens.Take("string") || !tokens.Identifier(out string key) || key == raw || !tokens.Take("=")) return false;

        bool conditional = tokens.Take(raw, "==", "null", "?", "\"\"", ":");
        if (!conditional)
        {
            if (!tokens.Take("string", ".", "Empty", ";", "if", "(", raw, "!=", "null")) return false;
            tokens.Take("&&", raw, "!=", "DBNull", ".", "Value");
            if (!tokens.Take(")", "{", key, "=")) return false;
        }
        if (!tokens.Take(raw, ".", "ToString", "(", ")")) return false;
        bool trim = tokens.Take(".", "Trim", "(", ")");
        if (!tokens.Take(";") || (!conditional && !tokens.Take("}"))) return false;
        List<string> removals = [];
        if (tokens.Take(key, "="))
        {
            if (!tokens.Take(key)) return false;
            while (tokens.Take(".", "Replace", "("))
            {
                if (!tokens.Literal(out string remove) || remove.Length != 1 || !char.IsWhiteSpace(remove[0])
                    || !tokens.Take(",", "\"\"", ")") || removals.Count >= 8) return false;
                removals.Add(remove);
            }
            if (removals.Count == 0 || !tokens.Take(";")) return false;
        }

        Func<ReportExecutionContext, string> read = context =>
        {
            BasicReportExpressionEvaluator.TryEvaluateQualifiedField(field, context, out object? value);
            string normalized = NativeDisplayRules.CellText(value);
            if (trim) normalized = normalized.Trim();
            foreach (string remove in removals) normalized = normalized.Replace(remove, "", StringComparison.Ordinal);
            return normalized;
        };

        return ReadAssignments(tokens, rules, method, key, field, read);
    }

    /// <summary>绑定同源比较表达式，或将整组完整的二选一和分类分支交给更严格的解析器。</summary>
    /// <param name="tokens">字段读取及清理语句之后的输入。</param>
    /// <param name="rules">本次准备阶段的显示规则。</param>
    /// <param name="method">唯一允许绑定的处理器名称。</param>
    /// <param name="key">清理后的字段变量名。</param>
    /// <param name="field">原字段限定名称，仅用于核对数据列绑定。</param>
    /// <param name="read">从当前行读取字段的受限函数。</param>
    /// <returns>全部目标唯一且可见性声明只涉及同组组件时返回真。</returns>
    private static bool ReadAssignments(DisplayRuleTokens tokens, NativeDisplayRules rules, string method, string key,
        string field, Func<ReportExecutionContext, string> read)
    {
        HashSet<string> visible = new(StringComparer.Ordinal);
        HashSet<string> reset = new(StringComparer.Ordinal);
        HashSet<string> compared = new(StringComparer.Ordinal);
        while (tokens.Identifier(out string target))
        {
            if (tokens.Take(".", "Visible", "="))
            {
                if (!visible.Add(target)) return false;
                while (!tokens.Take("true", ";"))
                    if (!tokens.Identifier(out string other) || !visible.Add(other) || !tokens.Take(".", "Visible", "=")) return false;
                continue;
            }
            if (!tokens.Take(".", "Checked", "=")) return false;
            if (tokens.Take("false", ";"))
            {
                if (!reset.Add(target)) return false;
                continue;
            }
            if (!tokens.Take(key)) return false;
            bool negate = tokens.Take("!=");
            if ((!negate && !tokens.Take("==")) || !tokens.Literal(out string expected) || !tokens.Take(";")
                || target == key || !compared.Add(target)
                || !rules.Bind<CheckBoxObject>(target, method, context => (read(context) == expected) != negate, field)) return false;
        }
        if (reset.Count == 0 && compared.Count == 0 && visible.Count <= 2)
            return ReadBranchOrPair(tokens, key, visible, rules, method, field, read);
        if (visible.Count != 0 && !visible.SetEquals(reset.Count == 0 ? compared : reset)) return false;
        if (reset.Count == 0) return compared.Count != 0;
        return compared.Count == 0 && tokens.Take("switch", "(", key, ")", "{")
            && ReadChoices(tokens, reset, rules, method, read);
    }

    /// <summary>解析单复选框条件分支或互补两项。允许先保存布尔比较再取反，或显式互斥分支，所有分支须完整赋值。</summary>
    /// <param name="tokens">局部布尔声明或条件分支的开头。</param>
    /// <param name="key">已核对的字段字符串变量。</param>
    /// <param name="visible">显式设置为可见的目标集合，可为空；非空时须与目标完全一致。</param>
    /// <param name="rules">本次准备阶段的显示规则。</param>
    /// <param name="method">唯一允许绑定的处理器名称。</param>
    /// <param name="field">原字段限定名称，仅用于核对数据列绑定。</param>
    /// <param name="read">从当前行读取字段的受限函数。</param>
    /// <returns>完整匹配且所有目标无歧义时返回真。</returns>
    private static bool ReadBranchOrPair(DisplayRuleTokens tokens, string key, HashSet<string> visible,
        NativeDisplayRules rules, string method, string field, Func<ReportExecutionContext, string> read)
    {
        if (visible.Contains(key)) return false;
        if (tokens.Take("bool"))
        {
            if (visible.Count is not (0 or 2)
                || !tokens.Identifier(out string flag) || flag == key || visible.Contains(flag)
                || !tokens.Take("=", key)) return false;
            bool negate = tokens.Take("!=");
            if ((!negate && !tokens.Take("==")) || !tokens.Literal(out string expected) || !tokens.Take(";")
                || !tokens.Identifier(out string first) || !TakeVisibleTarget(visible, first) || !tokens.Take(".", "Checked", "=", flag, ";")
                || !tokens.Identifier(out string second) || second == first || !TakeVisibleTarget(visible, second)
                || !tokens.Take(".", "Checked", "=", "!", flag, ";")) return false;
            return rules.Bind<CheckBoxObject>(first, method, context => (read(context) == expected) != negate, field)
                && rules.Bind<CheckBoxObject>(second, method, context => (read(context) == expected) == negate, field);
        }
        if (!tokens.Take("if", "(", key)) return false;
        bool conditionNegate = tokens.Take("!=");
        if ((!conditionNegate && !tokens.Take("==")) || !tokens.Literal(out string expectedValue) || !tokens.Take(")", "{")
            || !tokens.Identifier(out string firstTarget) || firstTarget == key || !tokens.Take(".", "Checked", "=")) return false;
        bool firstChecked = tokens.Take("true", ";");
        if (!firstChecked && !tokens.Take("false", ";")) return false;

        if (tokens.Take("}"))
        {
            // 单复选框 if/else 分支必须完整覆写勾选和取消两种状态，防止跨行残留。
            if (visible.Count > 1 || (visible.Count == 1 && !visible.Remove(firstTarget))) return false;
            string opposite = firstChecked ? "false" : "true";
            if (!tokens.Take("else", "{", firstTarget, ".", "Checked", "=", opposite, ";", "}")) return false;
            bool matchChecks = firstChecked != conditionNegate;
            return rules.Bind<CheckBoxObject>(firstTarget, method, context => (read(context) == expectedValue) == matchChecks, field);
        }

        if (conditionNegate || !firstChecked || visible.Count is not (0 or 2) || !TakeVisibleTarget(visible, firstTarget)
            || !tokens.Identifier(out string secondTarget) || secondTarget == firstTarget || secondTarget == key
            || !TakeVisibleTarget(visible, secondTarget) || !tokens.Take(".", "Checked", "=", "false", ";", "}", "else")) return false;
        if (tokens.Take("if"))
        {
            if (!tokens.Take("(", key, "==") || !tokens.Literal(out string alternative) || alternative == expectedValue
                || !tokens.Take(")") || !ReadAlternative(tokens, firstTarget, secondTarget) || !tokens.Take("else")) return false;
        }
        return ReadAlternative(tokens, firstTarget, secondTarget)
            && rules.Bind<CheckBoxObject>(firstTarget, method, context => read(context) == expectedValue, field)
            && rules.Bind<CheckBoxObject>(secondTarget, method, context => read(context) != expectedValue, field);
    }

    /// <summary>当存在显式可见性声明时消费并核对目标名；未声明可见性时放行。</summary>
    private static bool TakeVisibleTarget(HashSet<string> visible, string target) =>
        visible.Count == 0 || visible.Remove(target);

    /// <summary>核对非命中分支的两个固定赋值，防止遗漏目标导致沿用上一行状态。</summary>
    /// <param name="tokens">待核对的完整分支体。</param>
    /// <param name="first">第一项的组件名。</param>
    /// <param name="second">第二项的组件名。</param>
    /// <returns>第一项清空且第二项选中时返回真。</returns>
    private static bool ReadAlternative(DisplayRuleTokens tokens, string first, string second) =>
        tokens.Take("{", first, ".", "Checked", "=", "false", ";", second, ".", "Checked", "=", "true", ";", "}");

    /// <summary>核对每个分支均只选择已清空的一个对象且立即退出，兜底目标须与所有显式选项互斥。</summary>
    /// <param name="tokens">分类选择体。</param>
    /// <param name="remaining">尚未绑定的复选框名称。</param>
    /// <param name="rules">当前文档的目标绑定集合。</param>
    /// <param name="method">分类事件名。</param>
    /// <param name="read">按当前行读取并清理字段值。</param>
    /// <returns>所有选项和默认分支一一对应时返回真。</returns>
    private static bool ReadChoices(DisplayRuleTokens tokens, HashSet<string> remaining, NativeDisplayRules rules,
        string method, Func<ReportExecutionContext, string> read)
    {
        HashSet<string> choices = new(StringComparer.Ordinal);
        while (tokens.Take("case"))
        {
            if (!tokens.Literal(out string choice) || !choices.Add(choice) || !ReadChoice(tokens, remaining, out string target)
                || !rules.Bind<CheckBoxObject>(target, method, context => read(context) == choice)) return false;
        }
        return choices.Count > 0 && tokens.Take("default") && ReadChoice(tokens, remaining, out string fallback)
            && remaining.Count == 0 && tokens.Take("}")
            && rules.Bind<CheckBoxObject>(fallback, method, context => !choices.Contains(read(context)));
    }

    /// <summary>读取单一选中赋值和退出语句，防止同一目标被多个分支认领。</summary>
    /// <param name="tokens">分支冒号及赋值语句。</param>
    /// <param name="remaining">可供当前分支认领的目标。</param>
    /// <param name="target">匹配到的对象名。</param>
    /// <returns>完整且目标唯一时返回真。</returns>
    private static bool ReadChoice(DisplayRuleTokens tokens, HashSet<string> remaining, out string target)
    {
        target = "";
        return tokens.Take(":") && tokens.Identifier(out target) && remaining.Remove(target)
            && tokens.Take(".", "Checked", "=", "true", ";", "break", ";");
    }
}
