using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>显式转换仅含一个纯列表求和函数的高级矩阵报表。严格匹配完整函数体和每一处调用，移除脚本前拒绝事件及其他引用，原文档保持不变。</summary>
    /// <param name="source">调用方已经加载的 FRX 文档。</param>
    /// <param name="converted">成功时为只使用内置 Sum 的独立文档。遇到任何未验证的调用或代码时为空。</param>
    /// <returns>至少有一处合法聚合被改写且所有引用均已验证时返回真。转换不授权、不编译或执行脚本。</returns>
    public static bool TryConvertAdvancedListSum(XDocument source, out XDocument? converted)
    {
        ArgumentNullException.ThrowIfNull(source);
        converted = null;
        if (source.Root is not { } root || root.Name != "Report" || root.Descendants("ScriptText").Count() != 1
            || root.Element("ScriptText") is not { HasElements: false, HasAttributes: false }
            || root.DescendantsAndSelf().Attributes().Any(attribute => attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal)
                || attribute.Name.LocalName == "ScriptText" || attribute.Name.LocalName == "ScriptLanguage" && attribute.Value != "CSharp")
            || root.Descendants("AdvMatrixObject").FirstOrDefault() is not { } first || ReadStaticListSum(first) is not { } method
            || method.Equals("Sum", StringComparison.OrdinalIgnoreCase)) return false;
        var copy = new XDocument(source);
        copy.Root!.Element("ScriptText")!.Remove();
        int replaced = 0;
        string prefix = $"[{method}(";
        foreach (var attribute in copy.Root.DescendantsAndSelf().Attributes().Where(item => item.Value.Contains(method, StringComparison.Ordinal)))
        {
            string text = attribute.Value.Trim();
            if (attribute.Name != "Text" || attribute.Parent is not { } cell || cell.Name != "TableCell" || cell.Parent?.Name != "TableRow"
                || cell.Parent.Parent is not { } matrix || matrix.Name != "AdvMatrixObject" || GetString(matrix, "DataSource") is not { Length: > 0 } data
                || !text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(")]", StringComparison.Ordinal)) return false;
            string field = text[prefix.Length..^2].Trim();
            if (!IsAdvancedField(field, data) || field.Any(c => c is '(' or ')' or '"' or ';' || char.IsControl(c))
                || !cell.ElementsBeforeSelf("TableCell").Any() || !cell.Parent.ElementsBeforeSelf("TableRow").Any()
                || matrix.Element("Columns")?.Elements().All(item => item.Name == "Descriptor" && !item.HasElements) != true
                || matrix.Element("Rows")?.Elements().All(item => item.Name == "Descriptor" && !item.HasElements) != true) return false;
            string name = field[(data.Length + 2)..^1];
            var matches = root.Element("Dictionary")?.Descendants().Where(item => GetString(item, "Name") == data)
                .SelectMany(item => item.Elements("Column")).Count(item => GetString(item, "Name") == name);
            if (matches != 1) return false;
            attribute.Value = $"[Sum({field})]";
            replaced++;
        }
        if (replaced == 0 || copy.DescendantNodes().OfType<XText>().Any(node => node.Value.Contains(method, StringComparison.Ordinal))) return false;
        converted = copy;
        return true;
    }

    /// <summary>验证脚本全文是否只有一个从零开始遍历输入列表并原样累加的函数。不会编译或执行模板代码。</summary>
    /// <param name="source">原始矩阵，脚本仅从所属报表读取。</param>
    /// <returns>可以投影为内置 Sum 的方法名。多方法、不同参数、额外语句或其他语义均不作推断。</returns>
    private static string? ReadStaticListSum(XElement source)
    {
        var script = source.Document?.Root?.Element("ScriptText")?.Value;
        if (string.IsNullOrWhiteSpace(script) || script.Length > 8192 ||
            !script.Contains("List<dynamic>", StringComparison.Ordinal) || !script.Contains("foreach", StringComparison.Ordinal)) return null;
        const string pattern = """
            \A \s* (?: using \s+ [\w.]+ \s* ; \s* )*
            namespace \s+ FastReport \s* \{ \s* public \s+ class \s+ ReportScript \s* \{ \s*
            public \s+ object \s+ (?<method>[a-zA-Z_]\w*) \s* \( \s* List<dynamic> \s+ (?<input>[a-zA-Z_]\w*) \s* \) \s* \{ \s*
            dynamic \s+ (?<acc>[a-zA-Z_]\w*) \s* = \s* 0 \s* ; \s*
            foreach \s* \( \s* dynamic \s+ (?<item>[a-zA-Z_]\w*) \s+ in \s+ (?<list>[a-zA-Z_]\w*) \s* \) \s*
            (?<left>[a-zA-Z_]\w*) \s* \+= \s* (?<right>[a-zA-Z_]\w*) \s* ; \s*
            return \s+ (?<result>[a-zA-Z_]\w*) \s* ; \s* \} \s* \} \s* \} \s* \z
            """;
        var match = Regex.Match(script, pattern, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking);
        if (!match.Success) return null;
        var names = match.Groups;
        string input = names["input"].Value, item = names["item"].Value, accumulator = names["acc"].Value;
        if (input == item || input == accumulator || accumulator == item ||
            names["list"].Value != input || names["right"].Value != item ||
            names["left"].Value != accumulator || names["result"].Value != accumulator) return null;
        return names["method"].Value;
    }
}
