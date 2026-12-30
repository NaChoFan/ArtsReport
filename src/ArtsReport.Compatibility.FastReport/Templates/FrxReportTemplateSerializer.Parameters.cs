using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Serialization;

namespace ArtsReport.Compatibility.FastReport;

public sealed partial class FrxReportTemplateSerializer
{
    /// <summary>把已声明的原生参数方括号引用明确为产品Parameters路径，保护字符串/注释，不重写定义默认值或脚本正文。</summary>
    private static void NormalizeParameterReferences(XElement root, IEnumerable<ReportParameter> parameters, ReportLoadOptions options)
    {
        HashSet<string> paths = ReportParameterTree.Enumerate(parameters).Select(entry => entry.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0) return;
        HashSet<string> sourceNames = root.Elements("Dictionary").SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal))
            .SelectMany(e => new[] { GetString(e, "Name"), GetString(e, "Alias"), GetString(e, "ReferenceName") })
            .Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> attributes = new(StringComparer.Ordinal)
        {
            "Text", "Expression", "Filter", "Condition", "DataColumn", "CategoryExpression", "ValueExpression",
            "RowExpression", "ColumnExpression", "ImageSourceExpression", "CheckedExpression", "Label", "ConnectionStringExpression",
        };
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (element.Name.LocalName == "Parameter" && !element.Ancestors().Any(parent => parent.Name.LocalName.EndsWith("DataSource", StringComparison.Ordinal))) continue;
            foreach (XAttribute attribute in element.Attributes().Where(a => attributes.Contains(a.Name.LocalName)))
            {
                if (attribute.Name.LocalName == "Text" && (!GetBool(element, "AllowExpressions", true)
                    || element.Ancestors("TableObject").Any(table => !GetBool(table, "AllowExpressions", true)))) continue;
                (string open, string close) = attribute.Name.LocalName == "Text" ? GetBracketPair(GetString(element, "Brackets") ?? "[,]") : ("[", "]");
                string Rewrite(string name, string original)
                {
                    name = name.Trim();
                    if (name.StartsWith("Parameters.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Fields.", StringComparison.OrdinalIgnoreCase) || !paths.Contains(name)) return original;
                    if (sourceNames.Any(source => name.StartsWith(source + ".", StringComparison.OrdinalIgnoreCase)))
                    {
                        ReportUnsupported(element, options, "FRX_PARAMETER_REFERENCE_AMBIGUOUS", "参数与数据源命名域冲突，请显式使用Parameters完整路径。");
                        throw new ReportTemplateSerializationException("FRX参数引用有歧义，不能猜测其所属命名域。");
                    }
                    return open + "Parameters." + name + close;
                }
                if (attribute.Name.LocalName == "DataColumn" && !attribute.Value.Contains('['))
                    attribute.Value = Rewrite(attribute.Value, attribute.Value);
                else
                {
                    string pattern = open == "[" && close == "]" ? @"\[([^\[\]]+)\]" : Regex.Escape(open) + "(.*?)" + Regex.Escape(close);
                    string RewriteExpression(string expression) => ReportTextExpressionParser.RewriteCode(expression,
                        code => Regex.Replace(code, pattern, match => Rewrite(match.Groups[1].Value, match.Value), RegexOptions.CultureInvariant));
                    // 正文中的引号是可见标点。只在完整表达式内部按代码字面量和注释规则保护原文。
                    attribute.Value = attribute.Name.LocalName == "Text"
                        ? ReportTextExpressionParser.Replace(attribute.Value, open, close, part => RewriteExpression(open + part.InnerText + close))
                        : RewriteExpression(attribute.Value);
                }
            }
        }
    }
}
