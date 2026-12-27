using System.Text.RegularExpressions;
using ArtsReport.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArtsReport.Scripting;

// 只把报表字段/参数记号映射到同一运行上下文；表达式语法/类型/执行仍由Roslyn负责，不能失败后回退静态文字。
internal sealed partial class CSharpReportExpression : CSharpSyntaxRewriter
{
    internal static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest, kind: SourceCodeKind.Script);
    private readonly HashSet<string> _sources;
    private readonly HashSet<string> _parameterNames;
    private readonly HashSet<string> _currentFieldNames;
    private readonly ReportDocument? _document;
    private readonly string? _currentSourceName;
    private CSharpReportExpression(ReportScriptGlobals globals)
    {
        _sources = new(StringComparer.OrdinalIgnoreCase);
        _parameterNames = new(globals.Context.Parameters.Names, StringComparer.OrdinalIgnoreCase);
        // 仅读键名，不读取字段值/业务getter或关系；每次Prepare使用当下行，不能借其他表的键猜上下文。
        _currentFieldNames = new(globals.Context.CurrentRow?.FieldNames ?? [], StringComparer.OrdinalIgnoreCase);
        _document = globals.Host?.Document;
        _currentSourceName = globals.Context.CurrentDataSourceName;
        // 未注入宿主的会话仍支持Fields/Parameters，不借助反射搜程序集或猜表。
        foreach (ReportDataTable table in globals.Context.Tables) _sources.Add(table.Name);
        if (_document is not null)
        {
            foreach (ReportDataSource source in _document.DataSources)
            { _sources.Add(source.Name); if (!string.IsNullOrWhiteSpace(source.Alias)) _sources.Add(source.Alias); }
        }
    }

    internal static string Prepare(string expression, ReportScriptGlobals globals)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expression);
        string code = expression.Trim();
        if (code.StartsWith('[') && ReportTextExpressionParser.Find(code) is { Count: 1 } spans && spans[0].Length == code.Length)
            code = spans[0].InnerText;
        CSharpReportExpression rewriter = new(globals);
        string sources = string.Join('|', rewriter._sources.Append("Fields").Append("Parameters").Where(name => !string.IsNullOrWhiteSpace(name)).Select(Regex.Escape));
        code = ReportTextExpressionParser.RewriteCode(code, part => Regex.Replace(part,
            @"\[((?:" + sources + @")\.[\p{L}_][\p{L}\p{N}_.]*)\]", "($1)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase));
        ExpressionSyntax syntax = Parse(code);
        return rewriter.Visit(syntax)!.ToFullString();
    }

    internal static ExpressionSyntax Parse(string code)
    {
        // ParseExpression单独调用不建立await上下文；用仅供语法分析的async Lambda包裹，绝不执行此包装。
        ExpressionSyntax parsed = SyntaxFactory.ParseExpression("async () => (\n" + code + "\n)", options: ParseOptions, consumeFullText: true);
        if (parsed.ContainsDiagnostics || parsed is not ParenthesizedLambdaExpressionSyntax { ExpressionBody: ParenthesizedExpressionSyntax body })
            throw new ReportExpressionException("Calc要求一个完整的C#表达式，不能包含额外语句或不完整语法。");
        return body.Expression;
    }

    public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
    {
        // 先查当前上下文的完整键，再递归访问父对象。不同命名空间仍分派到各自正式入口。
        if (TryGetCompleteKeyRead(node, out string read))
            return SyntaxFactory.ParseExpression($"((dynamic){read})").WithTriviaFrom(node);
        if (node.Expression is not IdentifierNameSyntax root) return base.VisitMemberAccessExpression(node);
        string name = root.Identifier.ValueText, member = node.Name.Identifier.ValueText;
        string? replacement = null;
        if (name.Equals("Fields", StringComparison.OrdinalIgnoreCase)) replacement = $"Context.GetCurrentFieldValue({Quote(member)})";
        else if (name.Equals("Parameters", StringComparison.OrdinalIgnoreCase))
        {
            if (node.Parent is InvocationExpressionSyntax invocation && invocation.Expression == node && member is "Get" or "Set" or "TryGet")
                return base.VisitMemberAccessExpression(node);
            replacement = $"Parameters.Get({Quote(member)})";
        }
        else if (_sources.Contains(name)) replacement = $"GetReportField({Quote(name)}, {Quote(member)})";
        return replacement is null ? base.VisitMemberAccessExpression(node) : SyntaxFactory.ParseExpression($"((dynamic){replacement})").WithTriviaFrom(node);
    }

    /// <summary>共用简单成员链解析，仅合并当前参数袋/行的完整键；不跨方法/索引，不试读关系。</summary>
    private bool TryGetCompleteKeyRead(MemberAccessExpressionSyntax node, out string read)
    {
        Stack<string> names = new();
        ExpressionSyntax current = node;
        while (current is MemberAccessExpressionSyntax member && member.IsKind(SyntaxKind.SimpleMemberAccessExpression)
            && member.Name is IdentifierNameSyntax identifier)
        {
            names.Push(identifier.Identifier.ValueText);
            current = member.Expression;
        }
        read = string.Empty;
        // 单层访问沿旧入口，尤其Parameters.Get/Set/TryGet真实方法必须保留原调用语义。
        if (names.Count < 2 || current is not IdentifierNameSyntax root) return false;
        string name = root.Identifier.ValueText, path = string.Join('.', names);
        if (name.Equals("Parameters", StringComparison.OrdinalIgnoreCase) && _parameterNames.Contains(path))
            read = $"Parameters.Get({Quote(path)})";
        else if (!name.Equals("Parameters", StringComparison.OrdinalIgnoreCase)
            && (name.Equals("Fields", StringComparison.OrdinalIgnoreCase) || _sources.Contains(name))
            && (_currentFieldNames.Contains(path) || IsDeclaredRelatedField(path)))
            // 显式源仍由正式入口核对活动行；关系只在执行时求值，不在此试读。
            read = name.Equals("Fields", StringComparison.OrdinalIgnoreCase)
                ? $"Context.GetCurrentFieldValue({Quote(path)})" : $"GetReportField({Quote(name)}, {Quote(path)})";
        return read.Length > 0;
    }

    private static string Quote(string value) => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(value)).ToFullString();
}
