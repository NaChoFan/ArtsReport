using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Scripting.DisplayRules;
#if !ARTSREPORT_NO_SCRIPTS
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

namespace ArtsReport.Scripting.LanguageService;

/// <summary>
/// 基于当前 <see cref="ReportDocument"/> 与 Roslyn 语法树的纯本地、离线报表 C# 脚本语言服务。
/// 过程零执行、不依赖外部语言进程，提供报表组件/字段/参数/成员补全与符号悬浮提示。
/// </summary>
public sealed partial class LocalReportScriptLanguageService : IReportScriptLanguageService
{
    private const int MaxSuggestions = 64;

    /// <summary>默认共享实例，无内部可变状态。</summary>
    public static LocalReportScriptLanguageService Instance { get; } = new();

    /// <inheritdoc />
    public Task<ReportScriptCompletionResult> GetCompletionsAsync(
        ReportDocument report,
        string scriptCode,
        int cursorOffset,
        bool explicitTrigger,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();

        string code = scriptCode ?? string.Empty;
        int offset = Math.Clamp(cursorOffset, 0, code.Length);

        if (TryBuildStringArgumentCompletion(report, code, offset, cancellationToken, out ReportScriptCompletionResult? stringResult))
            return Task.FromResult(stringResult!);

        if (IsInsideCommentOrString(code, offset))
            return Task.FromResult(new ReportScriptCompletionResult(offset, offset, []));

        if (TryBuildMemberAccessCompletion(report, code, offset, cancellationToken, out ReportScriptCompletionResult? memberResult))
            return Task.FromResult(memberResult!);

        ReportScriptCompletionResult identifierResult = BuildIdentifierCompletion(report, code, offset, explicitTrigger, cancellationToken);
        return Task.FromResult(identifierResult);
    }

    /// <inheritdoc />
    public Task<ReportScriptHoverInfo?> GetHoverAsync(
        ReportDocument report,
        string scriptCode,
        int cursorOffset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();

        string code = scriptCode ?? string.Empty;
        if (code.Length == 0) return Task.FromResult<ReportScriptHoverInfo?>(null);

        int offset = Math.Clamp(cursorOffset, 0, code.Length);
        if (TryBuildQuotedFieldHover(report, code, offset, out ReportScriptHoverInfo? fieldHover))
            return Task.FromResult<ReportScriptHoverInfo?>(fieldHover);

        if (!TryGetIdentifierSpan(code, offset, out int start, out int end))
            return Task.FromResult<ReportScriptHoverInfo?>(null);

        string token = code[start..end];
        if (TryFindMemberReceiverBefore(code, start, out string receiverChain))
        {
            string? receiverType = ResolveExpressionType(report, code, start, receiverChain, cancellationToken);
            if (!string.IsNullOrWhiteSpace(receiverType))
            {
                ReportScriptMemberCatalog.MemberDescriptor? member = ReportScriptMemberCatalog
                    .GetMembersForType(receiverType)
                    .FirstOrDefault(item => string.Equals(item.Name, token, StringComparison.Ordinal));
                if (member is not null)
                    return Task.FromResult<ReportScriptHoverInfo?>(new ReportScriptHoverInfo(member.Name, member.Detail, member.Documentation, start, end));
            }
        }

        return Task.FromResult(ResolveSymbolHover(report, code, start, end, token, cancellationToken));
    }

    private static bool TryBuildStringArgumentCompletion(
        ReportDocument report,
        string code,
        int offset,
        CancellationToken cancellationToken,
        out ReportScriptCompletionResult? result)
    {
        result = null;
        if (!TryLocateOpenStringLiteral(code, offset, out int contentStart, out int contentEnd)) return false;

        int beforeQuote = contentStart - 1;
        string prefix = code[..Math.Max(0, beforeQuote)];
        Match match = StringArgumentCallRegex().Match(prefix);
        if (!match.Success) return false;

        string callName = match.Groups["method"].Value;
        string typed = code[contentStart..offset];
        List<ReportScriptCompletionItem> items = callName switch
        {
            "GetColumnValue" or "GetColumnValueNullable" => BuildColumnCompletions(report, typed),
            "GetParameterValue" or "SetParameterValue" or "GetVariableValue" or "Get" or "Set" or "Contains" => BuildParameterCompletions(report, typed),
            "FindObject" => BuildObjectNameCompletions(report, typed, cancellationToken),
            "GetTotalValue" => BuildTotalCompletions(report, typed),
            _ => [],
        };

        if (items.Count == 0 && !string.Equals(callName, "GetColumnValue", StringComparison.Ordinal)) return false;
        result = new ReportScriptCompletionResult(contentStart, contentEnd, items.Take(MaxSuggestions).ToArray());
        return true;
    }

    private static bool TryBuildMemberAccessCompletion(
        ReportDocument report,
        string code,
        int offset,
        CancellationToken cancellationToken,
        out ReportScriptCompletionResult? result)
    {
        result = null;
        int wordStart = offset;
        while (wordStart > 0 && IsIdentifierChar(code[wordStart - 1])) wordStart--;

        if (!TryFindMemberReceiverBefore(code, wordStart, out string receiverChain)) return false;
        string typed = code[wordStart..offset];

        string? receiverType = ResolveExpressionType(report, code, wordStart, receiverChain, cancellationToken);
        IReadOnlyList<ReportScriptMemberCatalog.MemberDescriptor> members = string.IsNullOrWhiteSpace(receiverType)
            ? ReportScriptMemberCatalog.GetMembersForType("object")
            : ReportScriptMemberCatalog.GetMembersForType(receiverType);

        List<ReportScriptCompletionItem> items = members
            .Where(member => MatchesPrefixOrSubstring(member.Name, typed))
            .OrderByDescending(member => ScoreMatch(member.Name, typed) + member.Boost)
            .ThenBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSuggestions)
            .Select(member => new ReportScriptCompletionItem(
                member.Name,
                member.InsertText,
                member.Kind,
                member.Detail,
                member.Documentation,
                member.Boost,
                member.CursorOffsetDelta,
                member.TriggerNextCompletion))
            .ToList();

        result = new ReportScriptCompletionResult(wordStart, offset, items);
        return true;
    }

    private static ReportScriptCompletionResult BuildIdentifierCompletion(
        ReportDocument report,
        string code,
        int offset,
        bool explicitTrigger,
        CancellationToken cancellationToken)
    {
        int wordStart = offset;
        while (wordStart > 0 && IsIdentifierChar(code[wordStart - 1])) wordStart--;
        string typed = code[wordStart..offset];

        if (!explicitTrigger && typed.Length == 0)
            return new ReportScriptCompletionResult(offset, offset, []);

        Dictionary<string, ReportScriptCompletionItem> candidates = new(StringComparer.Ordinal);
        void Add(ReportScriptCompletionItem item)
        {
            if (MatchesPrefixOrSubstring(item.Label, typed))
                candidates.TryAdd(item.Label, item);
        }

        // 1. 当前作用域内的局部变量与参数优先
        foreach ((string name, string typeName) in CollectScopedVariables(code, offset, cancellationToken))
            Add(new ReportScriptCompletionItem(name, name, "variable", typeName, $"当前方法内的局部变量或参数（类型：{typeName}）。", 55));

        // 2. 报表全局符号
        foreach (ReportScriptCompletionItem global in ReportScriptMemberCatalog.GlobalSymbols) Add(global);

        // 3. 当前模板组件与报表带名称
        foreach ((ReportComponent component, string bandName) in EnumerateComponentsWithBand(report, cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(component.Name)) continue;
            string friendly = ReportScriptMemberCatalog.GetComponentFriendlyType(component);
            string location = string.IsNullOrWhiteSpace(bandName) ? "当前模板" : $"位于 {bandName}";
            Add(new ReportScriptCompletionItem(component.Name, component.Name, "property", friendly, $"报表组件 {component.Name}（{friendly}，{location}）。", 45));
        }

        foreach (ReportBand band in report.Pages.SelectMany(page => page.Bands))
        {
            if (string.IsNullOrWhiteSpace(band.Name)) continue;
            Add(new ReportScriptCompletionItem(band.Name, band.Name, "property", $"报表带 ({band.Kind})", $"报表带 {band.Name}，可访问 Visible、Height 等属性。", 38));
        }

        // 4. 脚本中已定义的方法
        foreach (ReportScriptMethodInfo method in ReportScriptInspector.ExtractMethods(code, cancellationToken))
            Add(new ReportScriptCompletionItem(method.Name, $"{method.Name}()", "method", $"{method.ReturnType} {method.Name}({method.ParametersSummary})", $"当前脚本第 {method.StartLine} 行定义的方法。", 36, -1));

        // 5. 常用代码片段与 C# 关键字
        foreach (ReportScriptCompletionItem snippet in ReportScriptMemberCatalog.Snippets) Add(snippet);
        foreach (ReportScriptCompletionItem keyword in ReportScriptMemberCatalog.Keywords) Add(keyword);

        List<ReportScriptCompletionItem> ordered = candidates.Values
            .OrderByDescending(item => ScoreMatch(item.Label, typed) + item.Boost)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSuggestions)
            .ToList();

        return new ReportScriptCompletionResult(wordStart, offset, ordered);
    }

    private static List<ReportScriptCompletionItem> BuildColumnCompletions(ReportDocument report, string typed)
    {
        List<ReportScriptCompletionItem> items = [];
        foreach (ReportDataSource source in report.DataSources.Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.Name)))
        {
            string sourceCaption = string.IsNullOrWhiteSpace(source.Alias) || string.Equals(source.Alias, source.Name, StringComparison.Ordinal)
                ? source.Name
                : $"{source.Alias} ({source.Name})";
            foreach (ReportDataField field in source.Fields.Where(item => item.Enabled && !string.IsNullOrWhiteSpace(item.Name)))
            {
                string qualified = $"{source.Name}.{field.Name}";
                if (!MatchesPrefixOrSubstring(qualified, typed) && !MatchesPrefixOrSubstring(field.Name, typed)) continue;
                string typeText = string.IsNullOrWhiteSpace(field.DataType) ? "Object" : field.DataType;
                items.Add(new ReportScriptCompletionItem(
                    qualified,
                    qualified,
                    "field",
                    typeText,
                    $"数据源“{sourceCaption}”的字段“{field.Name}”（类型：{typeText}）。",
                    ScoreMatch(qualified, typed) + 40));
            }
        }
        return items.OrderByDescending(item => item.Boost).ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<ReportScriptCompletionItem> BuildParameterCompletions(ReportDocument report, string typed)
    {
        return report.Parameters
            .Where(param => !string.IsNullOrWhiteSpace(param.Name) && MatchesPrefixOrSubstring(param.Name, typed))
            .Select(param => new ReportScriptCompletionItem(
                param.Name,
                param.Name,
                "variable",
                string.IsNullOrWhiteSpace(param.DataType) ? "String" : param.DataType,
                $"报表参数“{param.Name}”，默认值：{(string.IsNullOrEmpty(param.DefaultValue) ? "（空）" : param.DefaultValue)}。",
                ScoreMatch(param.Name, typed) + 40))
            .OrderByDescending(item => item.Boost)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<ReportScriptCompletionItem> BuildTotalCompletions(ReportDocument report, string typed)
    {
        return report.Totals
            .Where(total => !string.IsNullOrWhiteSpace(total.Name) && MatchesPrefixOrSubstring(total.Name, typed))
            .Select(total => new ReportScriptCompletionItem(
                total.Name,
                total.Name,
                "variable",
                "汇总 (ReportTotal)",
                $"声明式运行汇总“{total.Name}”，表达式：{(string.IsNullOrWhiteSpace(total.Expression) ? "（未设置）" : total.Expression)}。",
                ScoreMatch(total.Name, typed) + 40))
            .OrderByDescending(item => item.Boost)
            .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<ReportScriptCompletionItem> BuildObjectNameCompletions(ReportDocument report, string typed, CancellationToken cancellationToken)
    {
        List<ReportScriptCompletionItem> items = [];
        foreach (ReportPage page in report.Pages.Where(item => !string.IsNullOrWhiteSpace(item.Name)))
        {
            if (MatchesPrefixOrSubstring(page.Name, typed))
                items.Add(new ReportScriptCompletionItem(page.Name, page.Name, "class", "ReportPage", $"报表页面 {page.Name}。", ScoreMatch(page.Name, typed) + 20));
        }
        foreach (ReportBand band in report.Pages.SelectMany(page => page.Bands).Where(item => !string.IsNullOrWhiteSpace(item.Name)))
        {
            if (MatchesPrefixOrSubstring(band.Name, typed))
                items.Add(new ReportScriptCompletionItem(band.Name, band.Name, "property", $"报表带 ({band.Kind})", $"报表带 {band.Name}。", ScoreMatch(band.Name, typed) + 30));
        }
        foreach ((ReportComponent component, string bandName) in EnumerateComponentsWithBand(report, cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(component.Name) || !MatchesPrefixOrSubstring(component.Name, typed)) continue;
            string friendly = ReportScriptMemberCatalog.GetComponentFriendlyType(component);
            items.Add(new ReportScriptCompletionItem(component.Name, component.Name, "property", friendly, $"报表组件 {component.Name}（{friendly}，位于 {bandName}）。", ScoreMatch(component.Name, typed) + 40));
        }
        return items.OrderByDescending(item => item.Boost).ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static ReportScriptHoverInfo? ResolveSymbolHover(
        ReportDocument report,
        string code,
        int start,
        int end,
        string token,
        CancellationToken cancellationToken)
    {
        ReportScriptCompletionItem? global = ReportScriptMemberCatalog.GlobalSymbols
            .FirstOrDefault(item => string.Equals(item.Label, token, StringComparison.Ordinal));
        if (global is not null)
            return new ReportScriptHoverInfo(global.Label, global.Detail, global.Documentation, start, end);

        foreach ((ReportComponent component, string bandName) in EnumerateComponentsWithBand(report, cancellationToken))
        {
            if (string.Equals(component.Name, token, StringComparison.Ordinal))
            {
                string friendly = ReportScriptMemberCatalog.GetComponentFriendlyType(component);
                return new ReportScriptHoverInfo(component.Name, friendly, $"当前模板组件，位于报表带 {bandName}。", start, end);
            }
        }

        ReportBand? band = report.Pages.SelectMany(page => page.Bands)
            .FirstOrDefault(item => string.Equals(item.Name, token, StringComparison.Ordinal));
        if (band is not null)
            return new ReportScriptHoverInfo(band.Name, $"报表带 ({band.Kind})", $"模板报表带，高度 {band.Height:0.##} mm。", start, end);

        ReportScriptMethodInfo? method = ReportScriptInspector.ExtractMethods(code, cancellationToken)
            .FirstOrDefault(item => string.Equals(item.Name, token, StringComparison.Ordinal));
        if (method is not null)
            return new ReportScriptHoverInfo($"{method.ReturnType} {method.Name}({method.ParametersSummary})", $"脚本方法（第 {method.StartLine} 行）", "当前报表脚本中定义的方法。", start, end);

        foreach ((string name, string typeName) in CollectScopedVariables(code, start, cancellationToken))
        {
            if (string.Equals(name, token, StringComparison.Ordinal))
                return new ReportScriptHoverInfo(name, typeName, $"当前方法作用域内的局部变量或参数（推断类型：{typeName}）。", start, end);
        }

        return null;
    }

    private static bool TryBuildQuotedFieldHover(ReportDocument report, string code, int offset, out ReportScriptHoverInfo? hover)
    {
        hover = null;
        if (!TryLocateClosedOrOpenStringLiteral(code, offset, out int contentStart, out int contentEnd)) return false;
        string literal = code[contentStart..contentEnd];
        int dot = literal.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot >= literal.Length - 1) return false;

        string sourceName = literal[..dot];
        string fieldName = literal[(dot + 1)..];
        ReportDataSource? source = report.DataSources.FirstOrDefault(item =>
            string.Equals(item.Name, sourceName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Alias, sourceName, StringComparison.OrdinalIgnoreCase));
        ReportDataField? field = source?.Fields.FirstOrDefault(item =>
            string.Equals(item.Name, fieldName, StringComparison.OrdinalIgnoreCase));
        if (source is null || field is null) return false;

        string status = source.Enabled && field.Enabled ? "已启用" : "已禁用";
        string typeText = string.IsNullOrWhiteSpace(field.DataType) ? "Object" : field.DataType;
        hover = new ReportScriptHoverInfo(
            $"{source.Name}.{field.Name}",
            $"字段 · {typeText}（{status}）",
            $"来自数据源“{source.Name}”，可在脚本中通过 Report.GetColumnValue(\"{source.Name}.{field.Name}\") 读取。",
            contentStart,
            contentEnd);
        return true;
    }

    private static string? ResolveExpressionType(
        ReportDocument report,
        string code,
        int offset,
        string receiverChain,
        CancellationToken cancellationToken)
    {
        string[] segments = receiverChain.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0) return null;

        string currentType = ResolveRootIdentifierType(report, code, offset, StripInvocation(segments[0]), cancellationToken);
        for (int index = 1; index < segments.Length; index++)
        {
            string memberName = StripInvocation(segments[index]);
            ReportScriptMemberCatalog.MemberDescriptor? descriptor = ReportScriptMemberCatalog
                .GetMembersForType(currentType)
                .FirstOrDefault(item => string.Equals(item.Name, memberName, StringComparison.Ordinal));
            if (descriptor is null) return "object";
            currentType = descriptor.ReturnType;
        }
        return currentType;
    }

    private static string ResolveRootIdentifierType(
        ReportDocument report,
        string code,
        int offset,
        string identifier,
        CancellationToken cancellationToken)
    {
        switch (identifier)
        {
            case "Report": return "ReportHost";
            case "Parameters": return "Parameters";
            case "Row": return "Row";
            case "string" or "String": return "string_static";
            case "decimal" or "Decimal": return "decimal_static";
            case "Convert": return "Convert_static";
            case "Math": return "Math_static";
            case "DateTime": return "DateTime_static";
            case "Color": return "Color_static";
        }

        foreach (ReportComponent component in NativeDisplayRules.EnumerateComponents(report, cancellationToken))
        {
            if (string.Equals(component.Name, identifier, StringComparison.Ordinal))
                return ReportScriptMemberCatalog.GetComponentTypeName(component);
        }

        if (report.Pages.SelectMany(page => page.Bands).Any(band => string.Equals(band.Name, identifier, StringComparison.Ordinal)))
            return "ReportBand";

        foreach ((string name, string typeName) in CollectScopedVariables(code, offset, cancellationToken))
        {
            if (string.Equals(name, identifier, StringComparison.Ordinal))
                return ReportScriptMemberCatalog.NormalizeTypeName(typeName);
        }

        return "object";
    }

    private static List<(string Name, string TypeName)> CollectScopedVariables(string code, int offset, CancellationToken cancellationToken)
    {
        List<(string Name, string TypeName)> results = [];
        if (string.IsNullOrWhiteSpace(code)) return results;

#if ARTSREPORT_NO_SCRIPTS
        throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
    }
#else
        SyntaxTree tree = ParseTree(code, cancellationToken);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot(cancellationToken);

        foreach (FieldDeclarationSyntax field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            string typeName = ReportScriptMemberCatalog.NormalizeTypeName(field.Declaration.Type.ToString());
            foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
                results.Add((variable.Identifier.ValueText, typeName));
        }

        MethodDeclarationSyntax? enclosingMethod = root.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(method => method.SpanStart <= offset && offset <= method.Span.End);
        if (enclosingMethod is null) return results;

        foreach (ParameterSyntax parameter in enclosingMethod.ParameterList.Parameters)
            results.Add((parameter.Identifier.ValueText, ReportScriptMemberCatalog.NormalizeTypeName(parameter.Type?.ToString())));

        foreach (LocalDeclarationStatementSyntax local in enclosingMethod.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            if (local.SpanStart > offset) continue;
            string declaredType = local.Declaration.Type.ToString();
            foreach (VariableDeclaratorSyntax variable in local.Declaration.Variables)
            {
                string resolvedType = string.Equals(declaredType, "var", StringComparison.Ordinal)
                    ? InferInitializerType(variable.Initializer?.Value)
                    : ReportScriptMemberCatalog.NormalizeTypeName(declaredType);
                results.Add((variable.Identifier.ValueText, resolvedType));
            }
        }

        return results;
    }

    private static string InferInitializerType(ExpressionSyntax? expression)
    {
        if (expression is null) return "object";
        string text = expression.ToString();
        if (expression is LiteralExpressionSyntax literal)
        {
            if (literal.IsKind(SyntaxKind.StringLiteralExpression)) return "string";
            if (literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression)) return "bool";
            if (literal.IsKind(SyntaxKind.NumericLiteralExpression)) return text.Contains('.') ? "decimal" : "int";
        }
        if (text.Contains(".ToString(", StringComparison.Ordinal) || text.Contains(".Trim(", StringComparison.Ordinal) || text.StartsWith("$\"", StringComparison.Ordinal))
            return "string";
        if (text.Contains("Convert.ToDecimal", StringComparison.Ordinal)) return "decimal";
        if (text.Contains("Convert.ToInt32", StringComparison.Ordinal)) return "int";
        if (text.Contains("Convert.ToBoolean", StringComparison.Ordinal)) return "bool";
        if (text.Contains("Convert.ToDateTime", StringComparison.Ordinal) || text.StartsWith("DateTime.", StringComparison.Ordinal)) return "DateTime";
        return "object";
    }

#endif
    private static IEnumerable<(ReportComponent Component, string BandName)> EnumerateComponentsWithBand(ReportDocument report, CancellationToken cancellationToken)
    {
        HashSet<ReportComponent> visited = [];
        foreach (ReportBand band in report.Pages.SelectMany(page => page.Bands))
        {
            Stack<ReportComponent> stack = new(band.Components);
            while (stack.TryPop(out ReportComponent? component))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!visited.Add(component)) continue;
                yield return (component, band.Name);
                if (component is ContainerObject container)
                {
                    foreach (ReportComponent child in container.Components) stack.Push(child);
                }
                else if (component is TableObject table)
                {
                    foreach (ReportComponent cellChild in table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Components))
                        stack.Push(cellChild);
                }
            }
        }
    }

#if !ARTSREPORT_NO_SCRIPTS
    private static SyntaxTree ParseTree(string scriptCode, CancellationToken cancellationToken)
    {
        bool looksLikeClass = scriptCode.Contains("namespace ", StringComparison.Ordinal)
            || scriptCode.Contains("class ReportScript", StringComparison.Ordinal);
        CSharpParseOptions options = CSharpParseOptions.Default.WithKind(looksLikeClass ? SourceCodeKind.Regular : SourceCodeKind.Script);
        return CSharpSyntaxTree.ParseText(scriptCode, options, cancellationToken: cancellationToken);
    }

#endif
    private static bool TryFindMemberReceiverBefore(string code, int wordStart, out string receiverChain)
    {
        receiverChain = string.Empty;
        int index = wordStart - 1;
        while (index >= 0 && char.IsWhiteSpace(code[index])) index--;
        if (index < 0 || code[index] != '.') return false;

        int end = index;
        index--;
        int parenDepth = 0;
        while (index >= 0)
        {
            char ch = code[index];
            if (ch == ')') parenDepth++;
            else if (ch == '(')
            {
                if (parenDepth == 0) break;
                parenDepth--;
            }
            else if (parenDepth == 0 && !IsIdentifierChar(ch) && ch != '.' && ch != '?')
            {
                break;
            }
            index--;
        }

        string candidate = code[(index + 1)..end].Replace("?", string.Empty, StringComparison.Ordinal).Trim();
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        receiverChain = candidate;
        return true;
    }

    private static bool TryLocateOpenStringLiteral(string code, int offset, out int contentStart, out int contentEnd)
    {
        contentStart = 0;
        contentEnd = offset;
        int lineStart = offset > 0 ? code.LastIndexOf('\n', offset - 1) + 1 : 0;
        bool inString = false;
        int quotePos = -1;
        for (int i = lineStart; i < offset; i++)
        {
            if (code[i] == '/' && i + 1 < offset && code[i + 1] == '/' && !inString) return false;
            if (code[i] == '\\' && inString) { i++; continue; }
            if (code[i] == '"')
            {
                inString = !inString;
                if (inString) quotePos = i;
            }
        }
        if (!inString || quotePos < 0) return false;

        contentStart = quotePos + 1;
        int lineEnd = code.IndexOf('\n', offset);
        if (lineEnd < 0) lineEnd = code.Length;
        for (int i = offset; i < lineEnd; i++)
        {
            if (code[i] == '\\') { i++; continue; }
            if (code[i] == '"') { contentEnd = i; return true; }
        }
        contentEnd = offset;
        return true;
    }

    private static bool TryLocateClosedOrOpenStringLiteral(string code, int offset, out int contentStart, out int contentEnd)
    {
        return TryLocateOpenStringLiteral(code, offset, out contentStart, out contentEnd) && contentEnd > contentStart;
    }

    private static bool IsInsideCommentOrString(string code, int offset)
    {
        if (TryLocateOpenStringLiteral(code, offset, out _, out _)) return true;
        int lineStart = offset > 0 ? code.LastIndexOf('\n', offset - 1) + 1 : 0;
        bool inString = false;
        for (int i = lineStart; i < offset; i++)
        {
            if (code[i] == '\\' && inString) { i++; continue; }
            if (code[i] == '"') { inString = !inString; continue; }
            if (!inString && code[i] == '/' && i + 1 < offset && code[i + 1] == '/') return true;
        }
        return false;
    }

    private static bool TryGetIdentifierSpan(string code, int offset, out int start, out int end)
    {
        start = offset;
        end = offset;
        if (offset < code.Length && !IsIdentifierChar(code[offset]) && offset > 0 && IsIdentifierChar(code[offset - 1]))
            start = offset - 1;
        else if (offset >= code.Length && offset > 0 && IsIdentifierChar(code[offset - 1]))
            start = offset - 1;
        if (start >= code.Length || !IsIdentifierChar(code[start])) return false;

        end = start;
        while (start > 0 && IsIdentifierChar(code[start - 1])) start--;
        while (end < code.Length && IsIdentifierChar(code[end])) end++;
        return end > start;
    }

    private static string StripInvocation(string segment)
    {
        int paren = segment.IndexOf('(', StringComparison.Ordinal);
        return paren >= 0 ? segment[..paren].Trim() : segment.Trim();
    }

    private static bool IsIdentifierChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private static bool MatchesPrefixOrSubstring(string candidate, string typed)
    {
        if (string.IsNullOrEmpty(typed)) return true;
        return candidate.Contains(typed, StringComparison.OrdinalIgnoreCase);
    }

    private static int ScoreMatch(string candidate, string typed)
    {
        if (string.IsNullOrEmpty(typed)) return 0;
        if (string.Equals(candidate, typed, StringComparison.Ordinal)) return 100;
        if (candidate.StartsWith(typed, StringComparison.Ordinal)) return 80;
        if (candidate.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 60;
        return 20;
    }

    [GeneratedRegex(@"(?:^|[\s(=;,!?:])(?:[A-Za-z_][A-Za-z0-9_]*\.)*(?<method>GetColumnValue|GetColumnValueNullable|GetParameterValue|SetParameterValue|GetVariableValue|GetTotalValue|FindObject|Get|Set|Contains)\s*\(\s*$", RegexOptions.Compiled)]
    private static partial Regex StringArgumentCallRegex();
}
