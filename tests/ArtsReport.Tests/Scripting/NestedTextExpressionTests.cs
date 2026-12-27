using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Scripting;

/// <summary>嵌套表达式共享边界、格式位置和FRX重新打开门禁；不代表任意C#语法已支持。</summary>
public sealed class NestedTextExpressionTests
{
    /// <summary>嵌套/引号/转义/多字符括号/换行只返回最外层完整占位。</summary>
    [Theory]
    [InlineData("前[IIf([Fields.N], 1, 0)]后[B]", "[", "]", "IIf([Fields.N], 1, 0)", "B")]
    [InlineData("[F(\"a]b[\")][B]", "[", "]", "F(\"a]b[\")", "B")]
    [InlineData("[F(\"a\\\"]b\")][B]", "[", "]", "F(\"a\\\"]b\")", "B")]
    [InlineData("[F(@\"a\"\"]b\")][B]", "[", "]", "F(@\"a\"\"]b\")", "B")]
    [InlineData("[F(']')][B]", "[", "]", "F(']')", "B")]
    [InlineData("<%F(<%A%>, \"%>\")%><%B%>", "<%", "%>", "F(<%A%>, \"%>\")", "B")]
    [InlineData("[F(\n[A]\n)][B]", "[", "]", "F(\n[A]\n)", "B")]
    [InlineData("|A||B|", "|", "|", "A", "B")]
    public void BoundaryPreservesInnerText(string text, string open, string close, string first, string second)
    {
        var found = ReportTextExpressionParser.Find(text, open, close);
        Assert.Equal(new[] { first, second }, found.Select(item => item.InnerText));
        foreach (var item in found) Assert.Equal(open + item.InnerText + close, text.Substring(item.Index, item.Length));
        int calls = 0;
        string replaced = ReportTextExpressionParser.Replace(text, open, close, item => { calls++; return item.InnerText == first ? "一" : "二"; });
        Assert.Equal(2, calls); Assert.Equal(text.StartsWith("前", StringComparison.Ordinal) ? "前一后二" : "一二", replaced);
    }

    /// <summary>未闭合尾部不得退化成内部字段求值；合法前项仍能提交。</summary>
    [Theory]
    [InlineData("前[Missing([A])")]
    [InlineData("前[F(\"missing]\")")]
    [InlineData("前[F(\"missing])]")]
    public void UnclosedTailIsNotPartiallyEvaluated(string tail)
    {
        int calls = 0;
        Assert.Equal("好" + tail, ReportTextExpressionParser.Replace("[A]" + tail, "[", "]", _ => { calls++; return "好"; }));
        Assert.Equal(1, calls);
    }

    /// <summary>嵌套子字段不消耗格式位置，纯值与混合文本的Excel原始类型边界保持一致。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void NestedValueUsesOnePositionAndOneEvaluation(bool table)
    {
        const string text = "[F([A], \"x]y\")]|[B]|[C]";
        ReportComponent source = table ? new TableObject { Rows = [new() { Cells = [new() { Text = text, NumberFormat = Number(), AdditionalFormats = Extras() }] }] }
            : new TextObject { Text = text, NumberFormat = Number(), AdditionalFormats = Extras() };
        List<string> calls = [];
        var content = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (expression, _) => { calls.Add(expression); return calls.Count == 2 ? true : 1.25m; } }).Content;
        Assert.Equal(new[] { "[F([A], \"x]y\")]", "[B]", "[C]" }, calls);
        Assert.Equal("1.25|是|1.25", content is TextLayoutContent value ? value.Text : Assert.IsType<TableLayoutContent>(content).Rows[0].Cells[0].Text);
        if (content is TextLayoutContent mixed) { Assert.True(mixed.PreserveText); Assert.Null(mixed.NumericValue); }
        else Assert.True(Assert.IsType<TableLayoutContent>(content).Rows[0].Cells[0].PreserveText);
        var pure = Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(new TextObject { Text = "[F([A])]", NumberFormat = Number() }, 0, new() { EvaluateExpression = (expression, _) => { Assert.Equal("[F([A])]", expression); return 1.25m; } }).Content);
        Assert.Equal(1.25, pure.NumericValue);
    }

    /// <summary>嵌套FRX纯值和混合值经JSON/XML/FRX保存后，不丢括号、不拆求值；自定义分隔符同样保真。</summary>
    [Theory]
    [InlineData(false, false, TemplateFormat.Json)] [InlineData(false, false, TemplateFormat.Xml)] [InlineData(false, false, TemplateFormat.Frx)]
    [InlineData(true, false, TemplateFormat.Json)] [InlineData(true, false, TemplateFormat.Xml)] [InlineData(true, false, TemplateFormat.Frx)]
    [InlineData(false, true, TemplateFormat.Json)] [InlineData(false, true, TemplateFormat.Xml)] [InlineData(false, true, TemplateFormat.Frx)]
    [InlineData(true, true, TemplateFormat.Json)] [InlineData(true, true, TemplateFormat.Xml)] [InlineData(true, true, TemplateFormat.Frx)]
    public async Task NestedFrxRoundTrip(bool pure, bool custom, TemplateFormat format)
    {
        string open = custom ? "<%" : "[", close = custom ? "%>" : "]";
        string text = open + "F([Rows.N], \"x]y\")" + close + (pure ? "" : "|" + open + "B" + close);
        var element = new XElement("TextObject", new XAttribute("Name", "V"), new XAttribute("Text", text), new XAttribute("Brackets", open + "," + close),
            new XAttribute("Format", "Number"), new XAttribute("Format.UseLocale", "false"), new XAttribute("Format.DecimalDigits", "2"), new XAttribute("Format.DecimalSeparator", "."));
        var xml = new XElement("Report", new XElement("ReportPage", new XAttribute("Name", "P"), new XElement("DataBand", new XAttribute("Name", "D"), new XAttribute("Height", "37.8"), element)));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var model = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal(pure, !string.IsNullOrEmpty(model.Expression));
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        List<string> calls = [];
        var content = Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (expression, _) => { calls.Add(expression); return 1.25m; } }).Content);
        Assert.Equal(pure ? 1 : 2, calls.Count); Assert.Equal("[F([Fields.N], \"x]y\")]", calls[0]);
        Assert.Equal(pure ? "1.25" : "1.25|1.25", content.Text);
        Assert.Equal(pure ? 1.25 : null, content.NumericValue);
    }

    /// <summary>基础求值器也识别完整嵌套外壳，不能只修布局而把截断问题移到脚本入口。</summary>
    [Fact]
    public void BasicEvaluatorUsesSharedOuterBoundary()
    {
        var evaluator = new BasicReportExpressionEvaluator();
        var options = new ExpressionEvaluationOptions { ExecutionContext = new() { CurrentRow = new(new Dictionary<string, object?> { ["N"] = 1 }) } };
        Assert.Equal(3, evaluator.Evaluate("[[Fields.N]+2]", options));
    }

    private static ReportNumberFormat Number() => new() { UseLocale = false, DecimalDigits = 2 };
    private static List<ReportExpressionFormat> Extras() => [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是" } }];
}
