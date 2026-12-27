namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>表达式临时编辑会话；取消时无需修改模型或撤销栈。</summary>
public sealed class DesignerExpressionDraft
{
    /// <summary>获取或设置当前草稿文本。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>用候选片段替换指定选区，越界位置收敛到文本范围，返回新光标位置。</summary>
    public int Insert(string snippet, int start, int end)
    {
        start = Math.Clamp(start, 0, Text.Length);
        end = Math.Clamp(end, start, Text.Length);
        Text = Text[..start] + snippet + Text[end..];
        return start + snippet.Length;
    }

    /// <summary>检查圆括号、字段括号与引号闭合；不是完整 C# 编译，也不证明数据求值成功。</summary>
    public string? CheckStructure()
    {
        Stack<char> brackets = new();
        char quote = '\0';
        for (int index = 0; index < Text.Length; index++)
        {
            char current = Text[index];
            if (quote != '\0')
            {
                if (current == '\\') { index++; continue; }
                if (current == quote)
                {
                    if (index + 1 < Text.Length && Text[index + 1] == quote) { index++; continue; }
                    quote = '\0';
                }
                continue;
            }
            if (current is '\'' or '"') { quote = current; continue; }
            if (current is '(' or '[') brackets.Push(current);
            else if (current is ')' or ']')
            {
                if (brackets.Count == 0 || brackets.Pop() != (current == ')' ? '(' : '['))
                    return $"第 {index + 1} 个字符处括号不匹配。";
            }
        }
        if (quote != '\0') return "字符串引号未闭合。";
        return brackets.Count > 0 ? "表达式括号未闭合。" : null;
    }
}
