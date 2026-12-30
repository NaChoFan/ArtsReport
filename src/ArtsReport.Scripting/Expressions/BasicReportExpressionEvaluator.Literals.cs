using System.Runtime.CompilerServices;
using ArtsReport.Scripting.Expressions;
#if !ARTSREPORT_NO_SCRIPTS
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

namespace ArtsReport.Scripting;

public sealed partial class BasicReportExpressionEvaluator
{
    /// <summary>只读取完整的文本与字符常量。无动态代码时使用有限的字面量读取器，不加载编译器。</summary>
    private static bool TryEvaluateTextLiteral(string expression, out object? value)
    {
        value = null;
        if (!expression.StartsWith('"') && !expression.StartsWith('\'') && !expression.StartsWith("@\"", StringComparison.Ordinal)) return false;
#if ARTSREPORT_NO_SCRIPTS
        return StaticTextLiteral.TryParse(expression, out value);
#else
        if (!RuntimeFeature.IsDynamicCodeSupported) return StaticTextLiteral.TryParse(expression, out value);
        return TryParseRoslynLiteral(expression, out value);
#endif
    }

#if !ARTSREPORT_NO_SCRIPTS
    /// <summary>普通宿主沿用原有 C# 语法与错误诊断，拒绝含其他表达式的输入。</summary>
    /// <param name="expression">可能包含字面量的完整表达式。</param>
    /// <param name="value">成功时为字符串或单字符，否则为空。</param>
    /// <returns>是否完整匹配单个字面量。</returns>
    private static bool TryParseRoslynLiteral(string expression, out object? value)
    {
        value = null;
        var syntax = SyntaxFactory.ParseExpression(expression, consumeFullText: true);
        if (syntax is not LiteralExpressionSyntax literal || syntax.ContainsDiagnostics || literal.Token.Value is not (string or char)) return false;
        value = literal.Token.Value;
        return true;
    }
#endif
}
