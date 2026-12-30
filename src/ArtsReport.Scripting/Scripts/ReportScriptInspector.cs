using System.Text;
using ArtsReport.Core;
using ArtsReport.Scripting.DisplayRules;
#if !ARTSREPORT_NO_SCRIPTS
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

namespace ArtsReport.Scripting;

/// <summary>表示脚本中解析出的单个方法声明及位置信息。</summary>
public sealed record ReportScriptMethodInfo(
    string Name,
    string ReturnType,
    string ParametersSummary,
    bool IsEventHandler,
    int StartLine,
    int EndLine,
    int StartOffset,
    int EndOffset,
    string SourceText);

/// <summary>表示报表脚本中的一条 C# 语法诊断。</summary>
public sealed record ReportScriptSyntaxIssue(
    string Code,
    string Message,
    int Line,
    int Column,
    int StartOffset,
    int EndOffset);

/// <summary>表示模板中某个对象到脚本事件处理器的绑定关系。</summary>
public sealed record ReportScriptEventUsage(
    string OwnerKind,
    string OwnerName,
    string OwnerId,
    string EventName,
    string HandlerName,
    bool IsResolved,
    int? MethodStartLine);

/// <summary>表示当前模板在默认只读安全模式下的静态显示规则识别结果。</summary>
public sealed record ReportScriptRuleStatus(
    bool HasDisplayRules,
    bool HasRowAppearanceRules,
    bool HasImageCacheRules,
    string Summary);

/// <summary>表示对整份报表脚本的静态分析结果，过程不编译也不执行任何用户代码。</summary>
public sealed record ReportScriptAnalysis(
    bool HasScriptCode,
    IReadOnlyList<ReportScriptMethodInfo> Methods,
    IReadOnlyList<ReportScriptSyntaxIssue> SyntaxIssues,
    IReadOnlyList<ReportScriptEventUsage> EventUsages,
    ReportScriptRuleStatus RuleStatus);

/// <summary>定义设计器可一键生成的标准脚本事件代码模板类型。</summary>
public enum ReportScriptSnippetKind
{
    /// <summary>仅生成空的事件方法骨架。</summary>
    EmptyEventHandler,
    /// <summary>生成单个复选框按字段值判等的事件体。</summary>
    SingleCheckBox,
    /// <summary>生成两个复选框互斥勾选的事件体。</summary>
    MutualCheckBoxPair,
    /// <summary>生成按字段多分支勾选并含默认兜底的 switch 事件体。</summary>
    SwitchCheckBoxGroup,
}

/// <summary>表示向报表脚本插入或定位事件方法后的结果。</summary>
public sealed record ReportScriptEditResult(
    string ScriptCode,
    string HandlerName,
    int SelectionStart,
    int SelectionLength,
    int StartLine,
    bool Inserted);

/// <summary>
/// 提供对报表 C# 脚本的只读静态分析、事件索引定位与标准事件骨架生成能力。
/// 所有方法仅基于 Roslyn 语法树与受限词法规则，绝不执行模板代码。
/// </summary>
public static class ReportScriptInspector
{
    private const string DefaultReportScriptHeader = $$"""
        using System;
        using System.Data;
        using {{NativeReportScriptAdapter.ProductNamespace}};

        namespace {{NativeReportScriptAdapter.ScriptNamespace}}
        {
            public class {{NativeReportScriptAdapter.ScriptClass}}
            {
        """;

    /// <summary>分析整份报表的 C# 脚本方法、语法错误、全量事件绑定及只读显示规则匹配状态。</summary>
    /// <param name="report">要检查的报表文档。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>静态分析结果。</returns>
    public static ReportScriptAnalysis Analyze(ReportDocument report, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        cancellationToken.ThrowIfCancellationRequested();
        string code = report.ScriptCode ?? string.Empty;
        bool hasCode = !string.IsNullOrWhiteSpace(code);
        IReadOnlyList<ReportScriptMethodInfo> methods = hasCode ? ExtractMethods(code, cancellationToken) : [];
        IReadOnlyList<ReportScriptSyntaxIssue> syntaxIssues = hasCode ? ExtractSyntaxIssues(code, cancellationToken) : [];
        Dictionary<string, ReportScriptMethodInfo> methodLookup = new(StringComparer.Ordinal);
        foreach (ReportScriptMethodInfo method in methods) methodLookup.TryAdd(method.Name, method);
        List<ReportScriptEventUsage> usages = CollectEventUsages(report, methodLookup, cancellationToken);
        ReportScriptRuleStatus ruleStatus = InspectRuleStatus(report, hasCode, usages, syntaxIssues, cancellationToken);
        return new ReportScriptAnalysis(hasCode, methods, syntaxIssues, usages, ruleStatus);
    }

    /// <summary>在报表脚本文本中按名称查找方法声明。</summary>
    /// <param name="scriptCode">报表脚本原文。</param>
    /// <param name="handlerName">目标方法名。</param>
    /// <returns>匹配的方法信息；未找到时返回空。</returns>
    public static ReportScriptMethodInfo? FindMethod(string? scriptCode, string? handlerName)
    {
        if (string.IsNullOrWhiteSpace(scriptCode) || string.IsNullOrWhiteSpace(handlerName)) return null;
        string target = handlerName.Trim();
        return ExtractMethods(scriptCode).FirstOrDefault(method => string.Equals(method.Name, target, StringComparison.Ordinal));
    }

    /// <summary>根据对象名称与事件名生成合法的默认 C# 事件处理器名称。</summary>
    /// <param name="ownerName">报表、报表带或组件名称。</param>
    /// <param name="eventName">事件名称，例如 BeforePrint。</param>
    /// <returns>合法的 C# 标识符。</returns>
    public static string BuildDefaultHandlerName(string? ownerName, string eventName)
    {
        string safeOwner = SanitizeIdentifier(string.IsNullOrWhiteSpace(ownerName) ? "Report" : ownerName);
        string safeEvent = SanitizeIdentifier(string.IsNullOrWhiteSpace(eventName) ? "BeforePrint" : eventName);
        return $"{safeOwner}_{safeEvent}";
    }

    /// <summary>确保脚本中存在指定事件方法；已存在时直接返回其定位，不存在时安全插入标准骨架。</summary>
    /// <param name="scriptCode">当前报表脚本原文。</param>
    /// <param name="handlerName">事件处理器方法名。</param>
    /// <param name="snippetKind">新方法体使用的模板类型。</param>
    /// <param name="fieldPath">可选字段路径，例如“基本信息.民族”。</param>
    /// <param name="primaryComponent">主复选框或组件名。</param>
    /// <param name="secondaryComponent">辅助复选框名（互斥/默认分支时使用）。</param>
    /// <param name="matchValue">示例匹配常量值。</param>
    /// <returns>更新后的脚本文本与高亮定位信息。</returns>
    public static ReportScriptEditResult EnsureEventHandler(
        string? scriptCode,
        string handlerName,
        ReportScriptSnippetKind snippetKind = ReportScriptSnippetKind.EmptyEventHandler,
        string? fieldPath = null,
        string? primaryComponent = null,
        string? secondaryComponent = null,
        string? matchValue = null)
    {
        if (string.IsNullOrWhiteSpace(handlerName))
            throw new ArgumentException("事件处理器名称不能为空。", nameof(handlerName));
        string normalizedName = SanitizeIdentifier(handlerName.Trim());
        string current = scriptCode ?? string.Empty;
        if (FindMethod(current, normalizedName) is { } existing)
            return new ReportScriptEditResult(current, normalizedName, existing.StartOffset, existing.EndOffset - existing.StartOffset, existing.StartLine, false);

        string methodBlock = BuildMethodDeclaration(normalizedName, snippetKind, fieldPath, primaryComponent, secondaryComponent, matchValue);
        string updated = InsertMethodIntoScript(current, methodBlock);
        ReportScriptMethodInfo? inserted = FindMethod(updated, normalizedName);
        int start = inserted?.StartOffset ?? Math.Max(0, updated.IndexOf(normalizedName, StringComparison.Ordinal));
        int length = inserted is null ? normalizedName.Length : inserted.EndOffset - inserted.StartOffset;
        int line = inserted?.StartLine ?? 1;
        return new ReportScriptEditResult(updated, normalizedName, start, length, line, true);
    }

    /// <summary>生成指定脚本模板的方法源码预览，复用与正式插入完全一致的模板构造逻辑。</summary>
    /// <param name="handlerName">事件处理器方法名。</param>
    /// <param name="snippetKind">模板类型。</param>
    /// <param name="fieldPath">可选字段路径，例如“基本信息.民族”。</param>
    /// <param name="primaryComponent">主复选框或组件名。</param>
    /// <param name="secondaryComponent">次复选框名（互斥/多选分支时使用）。</param>
    /// <param name="matchValue">示例匹配常量值。</param>
    /// <returns>去除了类级缩进的预览 C# 方法声明文本。</returns>
    public static string PreviewEventHandler(
        string? handlerName,
        ReportScriptSnippetKind snippetKind,
        string? fieldPath = null,
        string? primaryComponent = null,
        string? secondaryComponent = null,
        string? matchValue = null)
    {
        string normalizedName = SanitizeIdentifier(string.IsNullOrWhiteSpace(handlerName) ? "Handler_BeforePrint" : handlerName.Trim());
        string declaration = BuildMethodDeclaration(normalizedName, snippetKind, fieldPath, primaryComponent, secondaryComponent, matchValue);
        string[] lines = declaration.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (lines[index].StartsWith("        ", StringComparison.Ordinal))
                lines[index] = lines[index][8..];
        }
        return string.Join('\n', lines);
    }

    /// <summary>从脚本文本提取全部方法声明及起止行号与偏移。</summary>
    /// <param name="scriptCode">脚本文本。</param>
    /// <param name="cancellationToken">可选取消令牌。</param>
    /// <returns>按源码顺序排列的方法列表。</returns>
    public static IReadOnlyList<ReportScriptMethodInfo> ExtractMethods(string? scriptCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(scriptCode)) return [];
#if ARTSREPORT_NO_SCRIPTS
        throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
    }

    /// <summary>静态版不能用空诊断冒充脚本语法检查成功。</summary>
    private static IReadOnlyList<ReportScriptSyntaxIssue> ExtractSyntaxIssues(string scriptCode, CancellationToken cancellationToken) =>
        throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
#else
        SyntaxTree tree = ParseTree(scriptCode, cancellationToken);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot(cancellationToken);
        List<ReportScriptMethodInfo> methods = [];
        foreach (MethodDeclarationSyntax method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileLinePositionSpan lines = tree.GetLineSpan(method.Span, cancellationToken);
            string parameters = string.Join(", ", method.ParameterList.Parameters.Select(p => $"{p.Type} {p.Identifier.ValueText}".Trim()));
            bool isEventHandler = method.ReturnType.ToString() == "void" && IsEventParameterList(method.ParameterList);
            methods.Add(new ReportScriptMethodInfo(
                method.Identifier.ValueText,
                method.ReturnType.ToString(),
                parameters,
                isEventHandler,
                lines.StartLinePosition.Line + 1,
                lines.EndLinePosition.Line + 1,
                method.SpanStart,
                method.Span.End,
                scriptCode.Substring(method.SpanStart, method.Span.Length)));
        }
        return methods;
    }

    private static bool IsEventParameterList(ParameterListSyntax list)
    {
        if (list.Parameters.Count != 2) return false;
        string first = list.Parameters[0].Type?.ToString() ?? string.Empty;
        string second = list.Parameters[1].Type?.ToString() ?? string.Empty;
        return first is "object" or "object?" or "System.Object"
            && (second == "EventArgs" || second.EndsWith(".EventArgs", StringComparison.Ordinal));
    }

    private static IReadOnlyList<ReportScriptSyntaxIssue> ExtractSyntaxIssues(string scriptCode, CancellationToken cancellationToken)
    {
        SyntaxTree tree = ParseTree(scriptCode, cancellationToken);
        List<ReportScriptSyntaxIssue> issues = [];
        foreach (Diagnostic diagnostic in tree.GetDiagnostics(cancellationToken))
        {
            if (diagnostic.Severity != DiagnosticSeverity.Error) continue;
            FileLinePositionSpan span = diagnostic.Location.GetLineSpan();
            issues.Add(new ReportScriptSyntaxIssue(
                diagnostic.Id,
                diagnostic.GetMessage(),
                span.StartLinePosition.Line + 1,
                span.StartLinePosition.Character + 1,
                diagnostic.Location.SourceSpan.Start,
                diagnostic.Location.SourceSpan.End));
            if (issues.Count >= 20) break;
        }
        return issues;
    }

    private static SyntaxTree ParseTree(string scriptCode, CancellationToken cancellationToken)
    {
        // 新旧报表类均按普通 C# 解析，保留顶层 Roslyn 脚本的语法。
        bool looksLikeClassScript = scriptCode.Contains("namespace ", StringComparison.Ordinal)
            || scriptCode.Contains("class ReportScript", StringComparison.Ordinal);
        CSharpParseOptions options = CSharpParseOptions.Default.WithKind(looksLikeClassScript ? SourceCodeKind.Regular : SourceCodeKind.Script);
        return CSharpSyntaxTree.ParseText(scriptCode, options, cancellationToken: cancellationToken);
    }

#endif
    private static List<ReportScriptEventUsage> CollectEventUsages(
        ReportDocument report,
        Dictionary<string, ReportScriptMethodInfo> methods,
        CancellationToken cancellationToken)
    {
        List<ReportScriptEventUsage> usages = [];
        AddUsage(usages, methods, "Report", report.Name, string.Empty, "StartReport", report.StartReportEvent);
        AddUsage(usages, methods, "Report", report.Name, string.Empty, "FinishReport", report.FinishReportEvent);
        foreach (ReportBand band in report.Pages.SelectMany(page => page.Bands))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddUsage(usages, methods, "Band", band.Name, band.Id, "BeforePrint", band.BeforePrintEvent);
        }
        foreach (ReportComponent component in NativeDisplayRules.EnumerateComponents(report, cancellationToken))
        {
            foreach (ReportScriptEventBinding binding in component.ScriptEvents)
                AddUsage(usages, methods, "Component", component.Name, component.Id, binding.EventName, binding.Code);
        }
        return usages;
    }

    private static void AddUsage(
        List<ReportScriptEventUsage> usages,
        Dictionary<string, ReportScriptMethodInfo> methods,
        string ownerKind,
        string ownerName,
        string ownerId,
        string eventName,
        string? handlerName)
    {
        if (string.IsNullOrWhiteSpace(handlerName)) return;
        string trimmed = handlerName.Trim();
        bool resolved = methods.TryGetValue(trimmed, out ReportScriptMethodInfo? method);
        usages.Add(new ReportScriptEventUsage(ownerKind, ownerName, ownerId, eventName, trimmed, resolved, method?.StartLine));
    }

    private static ReportScriptRuleStatus InspectRuleStatus(
        ReportDocument report,
        bool hasCode,
        List<ReportScriptEventUsage> usages,
        IReadOnlyList<ReportScriptSyntaxIssue> syntaxIssues,
        CancellationToken cancellationToken)
    {
        if (!hasCode)
        {
            string emptySummary = usages.Count == 0
                ? "当前模板未定义 C# 脚本。简单条件推荐使用复选框/组件表达式，无需脚本。"
                : $"模板绑定了 {usages.Count} 处事件，但报表脚本为空，可点击下方按钮快速补全方法。";
            return new ReportScriptRuleStatus(false, false, false, emptySummary);
        }
        if (syntaxIssues.Count > 0)
            return new ReportScriptRuleStatus(false, false, false, $"检测到 {syntaxIssues.Count} 处 C# 语法错误，修复后才能进行显示规则识别或脚本执行。");

        bool hasDisplay = NativeDisplayRules.Create(report, cancellationToken) is not null;
        bool hasRow = NativeRowAppearanceRules.Create(report, cancellationToken, out ImageCacheDeclaration? images) is not null;
        bool hasImage = images is not null;
        bool hasDirection = NativeRowDirectionRules.Create(report, cancellationToken) is not null;

        if (hasDisplay || hasRow || hasImage || hasDirection)
        {
            List<string> matched = [];
            if (hasDisplay) matched.Add("分类汇总/复选框显示规则");
            if (hasRow) matched.Add("逐行文字颜色/线条显隐规则");
            if (hasDirection) matched.Add("逐行文字阅读方向规则");
            if (hasImage) matched.Add("明细图片字典规则");
            return new ReportScriptRuleStatus(hasDisplay, hasRow || hasDirection, hasImage,
                $"已识别只读声明（{string.Join("、", matched)}），设计器预览与默认打印无需开启脚本执行即可自动生效。");
        }
        return new ReportScriptRuleStatus(false, false, false,
            "未命中内置只读显示规则：设计器默认预览不会执行自定义 C# 逻辑。简单判断可改用标准复选框模板或组件布尔表达式；完整 C# 逻辑需由宿主开启 AllowScriptExecution 后运行。");
    }

    private static string BuildMethodDeclaration(
        string handlerName,
        ReportScriptSnippetKind snippetKind,
        string? fieldPath,
        string? primaryComponent,
        string? secondaryComponent,
        string? matchValue)
    {
        string column = EscapeStringLiteral(string.IsNullOrWhiteSpace(fieldPath) ? "数据源.字段名" : fieldPath.Trim());
        string first = SanitizeIdentifier(string.IsNullOrWhiteSpace(primaryComponent) ? "CheckBox1" : primaryComponent);
        string second = SanitizeIdentifier(string.IsNullOrWhiteSpace(secondaryComponent) ? "CheckBox2" : secondaryComponent);
        if (string.Equals(first, second, StringComparison.Ordinal)) second = first + "Other";
        string expected = EscapeStringLiteral(string.IsNullOrWhiteSpace(matchValue) ? "指定值" : matchValue.Trim());

        string body = snippetKind switch
        {
            ReportScriptSnippetKind.SingleCheckBox => $$"""
                            object raw = Report.GetColumnValue("{{column}}");
                            string value = raw == null ? "" : raw.ToString().Trim();
                            {{first}}.Checked = value == "{{expected}}";
                """,
            ReportScriptSnippetKind.MutualCheckBoxPair => $$"""
                            object raw = Report.GetColumnValue("{{column}}");
                            string value = raw == null ? "" : raw.ToString().Trim();
                            {{first}}.Checked = value == "{{expected}}";
                            {{second}}.Checked = value != "{{expected}}";
                """,
            ReportScriptSnippetKind.SwitchCheckBoxGroup => $$"""
                            object raw = Report.GetColumnValue("{{column}}");
                            string value = raw == null ? "" : raw.ToString().Trim();
                            {{first}}.Checked = false;
                            {{second}}.Checked = false;
                            switch (value)
                            {
                                case "{{expected}}": {{first}}.Checked = true; break;
                                default: {{second}}.Checked = true; break;
                            }
                """,
            _ => "            // 在此编写事件逻辑，例如读取字段：Report.GetColumnValue(\"数据源.字段\")",
        };

        return $"        private void {handlerName}(object sender, EventArgs e)\n        {{\n{body}\n        }}";
    }

    /// <summary>只有空脚本需要生成 ArtsReport 声明，已有报表类沿用原命名空间和导入指令。</summary>
    /// <param name="current">插入前的报表脚本，允许为空白。</param>
    /// <param name="methodBlock">已生成的单个事件方法源码。</param>
    /// <returns>追加方法后的源码，顶层脚本不额外包装成报表类。</returns>
    private static string InsertMethodIntoScript(string current, string methodBlock)
    {
        if (string.IsNullOrWhiteSpace(current))
            return $"{DefaultReportScriptHeader}\n{methodBlock}\n    }}\n}}";

#if ARTSREPORT_NO_SCRIPTS
        throw new PlatformNotSupportedException(CSharpReportScriptEngine.DynamicScriptUnavailable);
#else
        SyntaxTree tree = ParseTree(current, CancellationToken.None);
        ClassDeclarationSyntax? reportClass = tree.GetCompilationUnitRoot()
            .DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(item => item.Identifier.ValueText == NativeReportScriptAdapter.ScriptClass);

        if (reportClass is not null && !reportClass.CloseBraceToken.IsMissing)
        {
            int insertIndex = reportClass.CloseBraceToken.SpanStart;
            string prefix = current[..insertIndex].TrimEnd('\r', '\n', ' ', '\t');
            string suffix = current[insertIndex..];
            string separator = prefix.EndsWith('{') ? "\n" : "\n\n";
            return $"{prefix}{separator}{methodBlock}\n    {suffix.TrimStart(' ', '\t')}";
        }

        string trimmed = current.TrimEnd('\r', '\n');
        return $"{trimmed}\n\n{methodBlock}\n";
#endif
    }

    /// <summary>将任意文本清理为合法的 C# 标识符（非法字符替换为下划线，数字开头补前导下划线）。</summary>
    /// <param name="raw">原始名称文本。</param>
    /// <returns>合法的 C# 标识符；空白时返回 <c>Handler</c>。</returns>
    public static string SanitizeIdentifier(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Handler";
        StringBuilder builder = new(raw.Length);
        foreach (char ch in raw.Trim())
        {
            if (builder.Length == 0)
            {
                if (char.IsLetter(ch) || ch == '_') builder.Append(ch);
                else if (char.IsDigit(ch)) { builder.Append('_'); builder.Append(ch); }
            }
            else if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                builder.Append(ch);
            }
            else
            {
                builder.Append('_');
            }
        }
        return builder.Length == 0 ? "Handler" : builder.ToString();
    }

    private static string EscapeStringLiteral(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
