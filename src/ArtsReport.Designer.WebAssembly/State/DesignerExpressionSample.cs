using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Scripting;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ArtsReport.Designer.WebAssembly.State;

/// <summary>只用作者显式提供的一条JSON记录试算基础表达式，不访问模板连接、文件、脚本或宿主对象。</summary>
public static partial class DesignerExpressionSample
{
    private static readonly Regex Tokens = new(@"(?:Fields|Parameters)\.[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*|\b(?:Upper|Lower|Len|IsNull|FormatNumber|true|false|null)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex SafeRemainder = new(@"^[\s0-9.,\[\]()+*/%<>=!&|\-]*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>按当前源架构读取样例后试算；样例和结果不写入模板，也不自动使用业务数据。</summary>
    /// <param name="report">只读取字段声明和参数默认值的当前模板。</param>
    /// <param name="dataSourceName">当前行源内部名称。</param>
    /// <param name="expression">最多2048字符的基础表达式，不接受汇总、页码或任意C#调用。</param>
    /// <param name="sampleJson">最多32768字符的单个JSON对象；必须是脱敏/合成数据，不是文件路径。</param>
    /// <param name="cancellationToken">开始及解析阶段的取消令牌。</param>
    /// <returns>成功值或中文失败说明，空值与空字符串分别展示。</returns>
    public static Task<DesignerExpressionSampleResult> EvaluateAsync(ReportDocument report, string? dataSourceName,
        string expression, string sampleJson, CancellationToken cancellationToken = default)
        => EvaluateCoreAsync(report, (dataSourceName, expression, sampleJson, false, null), cancellationToken);

    /// <summary>用同一安全流程试算普通行条件，只有实际bool结果才成功，不将数字/文本/null转换成条件。</summary>
    /// <param name="report">只读取架构与参数默认值的模板。</param>
    /// <param name="dataSourceName">普通当前行源内部名，不用于读取业务数据。</param>
    /// <param name="expression">与普通试算相同受限语法的条件表达式。</param>
    /// <param name="sampleJson">作者显式提供的单条脱敏JSON对象，不保存。</param>
    /// <param name="cancellationToken">沿原流程传播的取消令牌。</param>
    /// <returns>实际布尔结果或中文失败说明；不代表完整布局或其他记录也成功。</returns>
    public static Task<DesignerExpressionSampleResult> EvaluateConditionAsync(ReportDocument report, string? dataSourceName,
        string expression, string sampleJson, CancellationToken cancellationToken = default)
        => EvaluateCoreAsync(report, (dataSourceName, expression, sampleJson, true, null), cancellationToken);

    /// <summary>统一安全边界、JSON解析及单次基础求值；布尔契约在原始值上检查，不从显示文字猜类型。</summary>
    private static async Task<DesignerExpressionSampleResult> EvaluateCoreAsync(ReportDocument report,
        (string? Source, string Expression, string Json, bool RequireBoolean, string? MatrixName) input, CancellationToken cancellationToken)
    {
        var (dataSourceName, expression, sampleJson, requireBoolean, matrixName) = input;
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(sampleJson);
        cancellationToken.ThrowIfCancellationRequested();
        if (expression.Length > 2048 || sampleJson.Length > 32768) return Failure("表达式或样例超过试算长度上限。");
        Regex? matrixVariables = matrixName is null ? null : CreateMatrixVariablePattern(matrixName);
        if (matrixName is not null && matrixVariables is null) return Failure("矩阵试算名称须为ASCII字母或下划线开头的标识符，最长128字符；其他名称请用完整预览。");
        string? structure = new DesignerExpressionDraft { Text = expression }.CheckStructure();
        if (structure is not null) return Failure(structure);
        var issues = matrixName is null ? DesignerExpressionReferences.Check(report, dataSourceName, expression)
            : DesignerExpressionReferences.CheckMatrixCondition(report, matrixName, expression);
        if (issues.Count > 0) return Failure(issues[0].Message);

        // 只有显式提供的这一行可试算。其他表不能借用同名字段，仍由下方安全子集检查拒绝。
        if (matrixName is null) expression = DesignerExpressionReferences.AsCurrentRow(report, expression, dataSourceName);

        // 插值字符串需要完整脚本语义；宁可明确拒绝，也不把基础求值器的原样返回当结果。
        bool safe = !expression.Contains('$');
        int depth = 0;
        // 即便基础求值器本身不执行C#，仍显式拒绝未知语法，避免把“原样返回”错报为试算成功。
        ReportTextExpressionParser.RewriteCode(expression, code =>
        {
            foreach (char current in code)
            {
                if (current is '(' or '[') { if (++depth > 32) safe = false; }
                if (current is ')' or ']') depth--;
            }
            string safeCode = matrixVariables is null ? code : ReplaceMatrixSampleVariables(matrixVariables, code);
            if (!SafeRemainder.IsMatch(Tokens.Replace(safeCode, ""))) safe = false;
            return code;
        });
        if (!safe) return Failure("样例仅支持字段、参数、常量、四则运算及Upper/Lower/Len/IsNull/FormatNumber；汇总、页码、关系和脚本请使用完整预览。");
        // 仅做语法分析，不创建编译器/脚本会话。占位替换只发生在代码区，字面量中相同文字保持不变。
        string syntaxText = ReportTextExpressionParser.RewriteCode(expression, code =>
            Regex.Replace(matrixVariables is null ? code : ReplaceMatrixSampleVariables(matrixVariables, code), @"\[\s*(?:Fields|Parameters)\.[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*\s*\]", "0",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking));
        if (!string.IsNullOrWhiteSpace(expression))
        {
            var syntax = SyntaxFactory.ParseExpression(syntaxText, consumeFullText: true);
            var nodes = syntax.DescendantNodesAndSelf().ToArray();
            // 逗号只用于 FormatNumber 的可选精度，不能把元组或其他多参调用当成试算结果。
            if (syntax.ContainsDiagnostics || nodes.Any(node => node is AssignmentExpressionSyntax or RangeExpressionSyntax or TupleExpressionSyntax
                    or CollectionExpressionSyntax or ElementAccessExpressionSyntax or PostfixUnaryExpressionSyntax) ||
                nodes.OfType<BinaryExpressionSyntax>().Any(binary => binary.OperatorToken.Text is not
                    ("+" or "-" or "*" or "/" or "%" or "==" or "!=" or ">" or "<" or ">=" or "<=" or "&&" or "||")) ||
                nodes.OfType<InvocationExpressionSyntax>().Any(call => call.Expression is not IdentifierNameSyntax name ||
                    (name.Identifier.ValueText.Equals("FormatNumber", StringComparison.OrdinalIgnoreCase)
                        ? call.ArgumentList.Arguments.Count is not (1 or 2)
                        : call.ArgumentList.Arguments.Count != 1)))
                return Failure("基础表达式语法无效，或函数参数数量错误。FormatNumber 接受一个或两个参数，其他试算函数只接受一个参数。");
        }
        ReportDataSource? source = report.DataSources.FirstOrDefault(item => item.Enabled &&
            string.Equals(item.Name, dataSourceName, StringComparison.OrdinalIgnoreCase));
        var paths = DesignerExpressionReferences.FieldPaths(expression);
        if (source is not null && paths.Any(path => source.Fields.Any(field =>
            (string.Equals(field.Name, path, StringComparison.OrdinalIgnoreCase) || string.Equals(field.Path?.Trim(), path, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(field.Expression))))
            return Failure("计算字段依赖完整准备流程，单条样例不代替计算字段执行，请使用完整预览。");
        try
        {
            using JsonDocument json = JsonDocument.Parse(sampleJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return Failure("请提供单条JSON对象，不接受数组、文件路径或接口地址。");
            ReportExecutionContext context;
            if (matrixName is not null)
            {
                var sample = ReadMatrixSampleFrame(json.RootElement, matrixName);
                if (sample.Error is not null) return Failure(sample.Error);
                context = new() { CurrentMatrixCell = sample.Frame, Parameters = ReportParameterBag.FromDefinitions(report.Parameters) };
            }
            else
            {
                // 仅复制字段架构；不复制Source/Query/Connection。InlineJsonSources强制正文入口，绝不回退文件探测。
                ReportDataSource sampleSource = new() { Name = "__expression_sample", Kind = ReportDataSourceKind.Json,
                    Fields = source?.Fields ?? [] };
                ReportDataResolveOptions options = new();
                options.InlineJsonSources[sampleSource.Name] = sampleJson;
                ReportDataTable table = await new JsonDataSourceResolver().ResolveAsync(sampleSource, options, cancellationToken).ConfigureAwait(false);
                ReportDataRow row = table.Rows[0];
                foreach (string path in paths)
                {
                    ReportDataField? field = source?.Fields.FirstOrDefault(item =>
                        string.Equals(item.Name, path, StringComparison.OrdinalIgnoreCase) || string.Equals(item.Path?.Trim(), path, StringComparison.OrdinalIgnoreCase));
                    string? declaredPath = field?.Path;
                    string samplePath = string.IsNullOrWhiteSpace(declaredPath) ? path : declaredPath.Trim();
                    if (!row.TryGet(path, out _) || !ContainsSamplePath(json.RootElement, samplePath))
                        return Failure($"样例缺少字段 {path}；请显式提供值或null，不能以缺失冒充空值。");
                }
                context = new() { CurrentRow = row, Parameters = ReportParameterBag.FromDefinitions(report.Parameters) };
            }
            cancellationToken.ThrowIfCancellationRequested();
            object? value = new BasicReportExpressionEvaluator().Evaluate(expression, new() { ExecutionContext = context, RequireFiniteBasicArithmetic = true });
            // 直接字段读取可能沿未知类型的历史推断返回非有限值；最终数值也需核对，不能仅靠算术选项。
            if (value is double number && !double.IsFinite(number) || value is float single && !float.IsFinite(single))
                return Failure("试算结果不是有限数值，请检查除零、数值范围或溢出，并使用完整预览验证。");
            if (requireBoolean && value is not bool) return Failure("条件试算必须返回布尔值（true/false）；数字、文本或null不能作为条件，请修改表达式并完整预览。");
            string display = value switch { null or DBNull => "null（空值）", string text when text.Length == 0 => "\"\"（空字符串）",
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty };
            // 防止极端样例结果撑大属性面板；不把截断值当作原始值传回模型。
            return new(true, display.Length > 2048 ? display[..2048] + "…（显示已截断）" : display, null);
        }
        catch (JsonException) { return Failure("样例不是有效JSON对象，或嵌套过深。"); }
        catch (ReportDataSourceException exception) { return Failure(exception.Message); }
        catch (Exception exception) when (exception is ReportExpressionException or ArithmeticException or FormatException or InvalidCastException or System.Data.DataException)
        { return Failure("样例试算失败，请检查参数默认值及声明类型、字段类型、运算符和函数参数；实际值以完整预览为准。"); }
    }

    private static DesignerExpressionSampleResult Failure(string error) => new(false, null, error);

    /// <summary>仅检查作者是否显式提供字段，不转换类型；扁平完整键优先，显式null可表示空祖先。</summary>
    private static bool ContainsSamplePath(JsonElement root, string path)
    {
        static bool Find(JsonElement element, string name, out JsonElement value)
        {
            if (element.ValueKind == JsonValueKind.Object)
                foreach (JsonProperty property in element.EnumerateObject())
                    if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
            value = default;
            return false;
        }
        if (Find(root, path, out _)) return true;
        JsonElement current = root;
        foreach (string segment in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Null) return true;
            if (!Find(current, segment, out current)) return false;
        }
        return true;
    }
}

/// <summary>不含原始样例记录的临时试算结果。</summary>
/// <param name="Succeeded">是否完成受支持的单条样例试算。</param>
/// <param name="DisplayValue">用于页面显示的结果，绝不提交到模板。</param>
/// <param name="Error">失败时的中文说明。</param>
public sealed record DesignerExpressionSampleResult(bool Succeeded, string? DisplayValue, string? Error);
