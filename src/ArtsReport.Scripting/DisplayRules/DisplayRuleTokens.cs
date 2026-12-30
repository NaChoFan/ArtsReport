using System.Runtime.CompilerServices;
using System.Text;
using ArtsReport.Scripting.Expressions;
#if !ARTSREPORT_NO_SCRIPTS
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
#endif

namespace ArtsReport.Scripting.DisplayRules;

/// <summary>只读取有限长度的词法记号，按顺序核对固定语法。不生成表达式、编译单元或脚本实例。</summary>
internal sealed class DisplayRuleTokens
{
    private readonly List<(string Text, bool Identifier, string? Literal)> _tokens = [];
    private int _position;

    /// <summary>忽略正常注释与空白。拒绝指令、词法错误及越界输入，避免从错误恢复结果中提取规则。</summary>
    /// <param name="source">模板原文，仅用于分词。</param>
    /// <param name="cancellationToken">本次准备的取消令牌。</param>
    /// <returns>完整分词后才允许匹配，失败时不保留可用前缀。</returns>
    internal static DisplayRuleTokens? Read(string? source, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > 65536) return null;
#if ARTSREPORT_NO_SCRIPTS
        return ReadStatic(source, cancellationToken);
#else
        return RuntimeFeature.IsDynamicCodeSupported ? ReadRoslyn(source, cancellationToken) : ReadStatic(source, cancellationToken);
#endif
    }

#if !ARTSREPORT_NO_SCRIPTS
    /// <summary>普通宿主继续以 Roslyn 词法诊断为准，只保留规则匹配需要的记号信息。</summary>
    /// <param name="source">已检查长度的完整原文。</param>
    /// <param name="cancellationToken">每个记号的取消检查。</param>
    /// <returns>完整记号流，存在错误或指令时为空。</returns>
    private static DisplayRuleTokens? ReadRoslyn(string source, CancellationToken cancellationToken)
    {
        DisplayRuleTokens result = new();
        foreach (SyntaxToken token in SyntaxFactory.ParseTokens(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 注释里可能提到 C#。只检查实际词法记号和预处理指令，不能因说明文字拒绝整个声明。
            if (token.ContainsDiagnostics || token.ContainsDirectives || token.Text.Contains('#') || result._tokens.Count >= 16384) return null;
            if (token.IsKind(SyntaxKind.EndOfFileToken)) return result;
            result._tokens.Add((token.Text, token.IsKind(SyntaxKind.IdentifierToken) && token.Text == token.ValueText,
                token.IsKind(SyntaxKind.StringLiteralToken) ? token.ValueText : null));
        }
        return null;
    }

#endif
    /// <summary>Native AOT 仅识别下游固定规则需要的记号，遇到其他结构放弃整段，绝不运行脚本。</summary>
    /// <param name="source">已检查长度的完整声明。</param>
    /// <param name="cancellationToken">每个记号的取消检查。</param>
    /// <returns>完整匹配时为记号流，包含指令、转义标识符、插值、尾随非法内容时为空。</returns>
    private static DisplayRuleTokens? ReadStatic(string source, CancellationToken cancellationToken)
    {
        DisplayRuleTokens result = new();
        int index = 0;
        while (StaticTextLiteral.SkipTrivia(source, ref index))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result._tokens.Count >= 16384) return null;
            if (index == source.Length) return result;
            int start = index;
            string? literal = null;
            char first = source[index];
            bool identifier = first == '_' || char.IsLetter(first) || char.GetUnicodeCategory(first) == System.Globalization.UnicodeCategory.LetterNumber;
            if (identifier)
            {
                index++;
                while (index < source.Length && IsIdentifierPart(source[index])) index++;
            }
            else if (char.IsAsciiDigit(first))
            {
                while (index < source.Length && char.IsAsciiDigit(source[index])) index++;
            }
            else if (first is '"' or '@')
            {
                if (source.AsSpan(index).StartsWith("\"\"\"", StringComparison.Ordinal)
                    || !StaticTextLiteral.TryRead(source, ref index, out literal)) return null;
            }
            else if (index + 1 < source.Length && source.AsSpan(index, 2) is "==" or "!=" or ">=" or "++" or "+=" or "&&" or "||")
                index += 2;
            else if ("(){}[];,.%<>?:=!".Contains(first)) index++;
            else return null;

            string text = source[start..index];
            if (text.Contains('#')) return null;
            result._tokens.Add((text, identifier && !IsKeyword(text), literal));
        }
        return null;
    }

    /// <summary>允许中文和其他 Unicode 标识符，拒绝会改变标识符显示原文的格式控制字符。</summary>
    /// <param name="character">非首位的候选字符。</param>
    /// <returns>是否属于允许的字母、数字、连接符或组合标记。</returns>
    private static bool IsIdentifierPart(char character) => char.IsLetterOrDigit(character) || char.GetUnicodeCategory(character)
        is System.Globalization.UnicodeCategory.LetterNumber or System.Globalization.UnicodeCategory.NonSpacingMark
        or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.ConnectorPunctuation;

    /// <summary>固定规则中普通标识符不能占用 C# 保留字，允许使用上下文关键字作名称。</summary>
    /// <param name="text">未转义的标识符原文。</param>
    /// <returns>保留关键字返回真。</returns>
    private static bool IsKeyword(string text) => text is
        "abstract" or "as" or "base" or "bool" or "break" or "byte" or "case" or "catch" or "char" or "checked"
        or "class" or "const" or "continue" or "decimal" or "default" or "delegate" or "do" or "double" or "else"
        or "enum" or "event" or "explicit" or "extern" or "false" or "finally" or "fixed" or "float" or "for" or "foreach"
        or "goto" or "if" or "implicit" or "in" or "int" or "interface" or "internal" or "is" or "lock" or "long"
        or "namespace" or "new" or "null" or "object" or "operator" or "out" or "override" or "params" or "private"
        or "protected" or "public" or "readonly" or "ref" or "return" or "sbyte" or "sealed" or "short" or "sizeof"
        or "stackalloc" or "static" or "string" or "struct" or "switch" or "this" or "throw" or "true" or "try"
        or "typeof" or "uint" or "ulong" or "unchecked" or "unsafe" or "ushort" or "using" or "virtual" or "void"
        or "volatile" or "while" or "__arglist" or "__makeref" or "__reftype" or "__refvalue";

    /// <summary>全部声明和结束括号都须消费完毕，尾随内容会使整个转换失效。</summary>
    internal bool AtEnd => _position == _tokens.Count;

    /// <summary>读取分页条数的十进制正常量，拒绝零、负数、浮点、溢出和含后缀的字面量。</summary>
    /// <param name="count">匹配成功时为大于零的条数，失败时为零。</param>
    /// <returns>是否已消费一个有效的条数字面量。</returns>
    internal bool PositiveCount(out int count)
    {
        count = 0;
        if (AtEnd || !char.IsAsciiDigit(_tokens[_position].Text[0])
            || !int.TryParse(_tokens[_position].Text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out count) || count <= 0) return false;
        _position++;
        return true;
    }

    /// <summary>逐个比较完整词法记号，失败时游标不动，不能以字符串或注释伪造语句。</summary>
    /// <param name="expected">固定符号和已核对的变量标识符。</param>
    /// <returns>整段匹配时推进游标并返回真。</returns>
    internal bool Take(params ReadOnlySpan<string> expected)
    {
        if (expected.Length > _tokens.Count - _position) return false;
        for (int index = 0; index < expected.Length; index++)
            if (_tokens[_position + index].Text != expected[index]) return false;
        _position += expected.Length;
        return true;
    }

    /// <summary>读取普通标识符，排除转义写法，防止同一名称以多种拼写绕过重名检查。</summary>
    /// <param name="name">成功时为名称，否则为空串。</param>
    /// <returns>是否读取到未转义的标识符。</returns>
    internal bool Identifier(out string name)
    {
        name = "";
        if (AtEnd || !_tokens[_position].Identifier) return false;
        name = _tokens[_position].Text;
        _position++;
        return true;
    }

    /// <summary>逐段核对导入指令或命名空间中的普通限定名，忽略记号间的空白与注释。</summary>
    /// <param name="name">需要保留名称时传入接收文本的缓冲区，仅检查格式时可省略。</param>
    /// <returns>所有段均为有效标识符时返回真，失败时调用方应放弃整份声明。</returns>
    internal bool QualifiedName(StringBuilder? name = null)
    {
        if (!Identifier(out string first)) return false;
        name?.Append(first);
        while (Take("."))
        {
            if (!Identifier(out string part)) return false;
            name?.Append('.').Append(part);
        }
        return true;
    }

    /// <summary>只接收字符串常量，按 C# 词法还原换行等转义。返回值始终作为数据，不能作为代码二次解释。</summary>
    /// <param name="value">常量原值，读取失败时为空串。</param>
    /// <returns>插值、串接和调用均不能代替单个字面量。</returns>
    internal bool Literal(out string value)
    {
        value = "";
        if (AtEnd || _tokens[_position].Literal is not string literal) return false;
        value = literal;
        _position++;
        return true;
    }

    /// <summary>核对单个限定字段读取语句，用同一入口处理比较键、数值列和勾选字段。</summary>
    /// <param name="variable">接收字段的局部变量名。</param>
    /// <param name="column">表名与列名组成的原生字段路径。</param>
    /// <returns>是否为完整的只读字段声明。</returns>
    internal bool Column(out string variable, out string column)
    {
        variable = column = "";
        return Take("object") && Identifier(out variable) && Take("=", "Report", ".", "GetColumnValue", "(")
            && Literal(out column) && Take(")", ";");
    }
}
