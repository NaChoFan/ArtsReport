using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;

namespace ArtsReport.Tests.Scripting;

/// <summary>插值文字保护、孔内字段转换和真实C#执行门禁；不将边界扫描器当作完整语法验证器。</summary>
public sealed class InterpolatedExpressionCompatibilityTests
{
    /// <summary>合法C#插值及预期实际输出。</summary>
    public static IEnumerable<object[]> Cases()
    {
        yield return ["$\"[Rows.Keep] {[Rows.N]}\"", "[Rows.Keep] 2"];
        yield return ["$@\"a\"\"[Rows.Keep] {[Rows.N]}\"", "a\"[Rows.Keep] 2"];
        yield return ["@$\"a\"\"[Rows.Keep] {[Rows.N]}\"", "a\"[Rows.Keep] 2"];
        yield return ["$\"{{[Rows.Keep]}} {[Rows.N],4:D2}\"", "{[Rows.Keep]}   02"];
        yield return ["$\"{([Rows.N] > 0 ? \"[Rows.Keep]\" : \"no\")}\"", "[Rows.Keep]"];
        yield return ["$\"{$\"[Rows.Keep] {[Rows.N]}\"}\"", "[Rows.Keep] 2"];
        yield return ["$\"{new[] { [Rows.N], 3 }.Length}\"", "2"];
        yield return ["$\"{[Rows.N] /* ] [Rows.Keep] */}\"", "2"];
        yield return ["$\"{(global::System.Math.Abs([Rows.N]))}\"", "2"];
        yield return ["$\"{[Rows.N]:[Rows.Keep]}\"", "[Rows2Keep]"];
        yield return ["$\"\"\"[Rows.Keep] {[Rows.N]}\"\"\"", "[Rows.Keep] 2"];
        yield return ["$$\"\"\"{[Rows.Keep]} {{[Rows.N]}}\"\"\"", "{[Rows.Keep]} 2"];
        yield return ["$$\"\"\"{{{[Rows.N]}}}\"\"\"", "{2}"];
        yield return ["$$$\"\"\"{{[Rows.Keep]}} {{{[Rows.N]}}}\"\"\"", "{{[Rows.Keep]}} 2"];
        yield return ["$\"\"\"\"x\"\"\"[Rows.Keep] {[Rows.N]}\"\"\"\"", "x\"\"\"[Rows.Keep] 2"];
        yield return ["$\"\" + [Rows.N].ToString()", "2"];
        yield return ["$\"\"\"\n\n\"\"\" + [Rows.N].ToString()", "2"];
    }

    /// <summary>最外层文本只求值一次，孔内括号与引号不拆占位；字段替换后实际Roslyn输出正确。</summary>
    [Theory, MemberData(nameof(Cases))]
    public async Task RewriteAndExecute(string expression, string expected)
    {
        string rewritten = ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "2", StringComparison.Ordinal));
        Assert.DoesNotContain("[Rows.N]", rewritten, StringComparison.Ordinal);
        Assert.Equal(expected, await new CSharpReportScriptEngine().ExecuteAsync(rewritten, new() { AllowScriptExecution = true, Timeout = TimeSpan.FromSeconds(30) }));
        var found = ReportTextExpressionParser.Find("[" + expression + "]|[B]");
        Assert.Equal(2, found.Count); Assert.Equal(expression, found[0].InnerText);
        int calls = 0;
        var result = Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(new TextObject { Text = "[" + expression + "]|[B]" }, 0,
            new() { EvaluateExpression = (code, _) => { calls++; Assert.Equal(calls == 1 ? "[" + expression + "]" : "[B]", code); return calls == 1 ? expected : "后"; } }).Content);
        Assert.Equal(2, calls); Assert.Equal(expected + "|后", result.Text); Assert.True(result.PreserveText);
    }

    /// <summary>未闭合孔、未闭合孔内字符串与超深嵌套完整保留，不部分转换字段或消耗调用次数。</summary>
    [Theory]
    [InlineData("$\"{[Rows.N]\"")]
    [InlineData("$\"{F(\"unclosed [Rows.N])}\"")]
    [InlineData("$$\"\"\"{{[Rows.N]}\"\"\"")]
    public void InvalidInterpolationIsNotPartiallyRewritten(string expression)
    {
        Assert.Equal(expression, ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "2", StringComparison.Ordinal)));
        Assert.Empty(ReportTextExpressionParser.Find("[" + expression + "]"));
    }

    /// <summary>递归扫描深度上限避免合成报表耗尽栈；超限字符串保持原文。</summary>
    [Fact]
    public void DeepInterpolationIsPreserved()
    {
        string expression = "[Rows.N]";
        for (int index = 0; index < 140; index++) expression = "$\"{" + expression + "}\"";
        Assert.Equal(expression, ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "2", StringComparison.Ordinal)));
        Assert.Empty(ReportTextExpressionParser.Find("[" + expression + "]"));
    }

    /// <summary>公开改写回调不能收到字面量前缀，避免泛用转换破坏$或@语义。</summary>
    [Theory]
    [InlineData("$\"{[Rows.N]}\"")]
    [InlineData("$@\"{[Rows.N]}\"")]
    [InlineData("@$\"{[Rows.N]}\"")]
    [InlineData("$$\"\"\"{{[Rows.N]}}\"\"\"")]
    public void PrefixIsNotEditableCode(string expression)
    {
        string output = ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("$", "坏", StringComparison.Ordinal).Replace("@", "坏", StringComparison.Ordinal).Replace("[Rows.N]", "2", StringComparison.Ordinal));
        Assert.Equal(expression.Replace("[Rows.N]", "2", StringComparison.Ordinal), output);
    }

    /// <summary>连续六个引号不是合法单行空原始字符串，以Roslyn诊断为准，不擅自拆成空串和后续字段。</summary>
    [Fact]
    public async Task SixQuotesAreNotInventedAsEmptyRawString()
    {
        const string expression = "\"\"\"\"\"\" + [Rows.N]";
        Assert.Equal(expression, ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "2", StringComparison.Ordinal)));
        var error = await Assert.ThrowsAsync<ReportScriptException>(() => new CSharpReportScriptEngine().ExecuteAsync("\"\"\"\"\"\" + 2", new() { AllowScriptExecution = true }));
        Assert.Contains("CS8997", error.Message, StringComparison.Ordinal);
    }

    /// <summary>FRX纯值和混合文本经过三模板后，孔内字段转换而字面文字/格式区不变，写回原命名空间。</summary>
    [Theory]
    [InlineData(false, TemplateFormat.Json)] [InlineData(false, TemplateFormat.Xml)] [InlineData(false, TemplateFormat.Frx)]
    [InlineData(true, TemplateFormat.Json)] [InlineData(true, TemplateFormat.Xml)] [InlineData(true, TemplateFormat.Frx)]
    public async Task FrxRoundTrip(bool mixed, TemplateFormat format)
    {
        const string native = "$\"[Rows.Keep] {([Rows.N] > 0 ? \"[Rows.Keep]\" : \"no\")} {[Rows.N]:[Rows.Keep]}\"";
        const string normalized = "$\"[Rows.Keep] {([Fields.N] > 0 ? \"[Rows.Keep]\" : \"no\")} {[Fields.N]:[Rows.Keep]}\"";
        string text = (mixed ? "前" : "") + "[" + native + "]";
        var xml = new XElement("Report", new XElement("ReportPage", new XAttribute("Name", "P"), new XElement("DataBand", new XAttribute("Name", "D"), new XAttribute("DataSource", "Rows"), new XAttribute("Height", "37.8"),
            new XElement("TextObject", new XAttribute("Name", "V"), new XAttribute("Text", text)))));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var model = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal(mixed ? "前[" + normalized + "]" : "", model.Text);
        Assert.Equal(mixed ? null : "[" + normalized + "]", model.Expression);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        using MemoryStream output = new(); await new FrxReportTemplateSerializer().WriteAsync(report, output, new()); output.Position = 0;
        Assert.Equal(text, (string?)Assert.Single(XDocument.Load(output).Descendants("TextObject")).Attribute("Text"));
    }

    /// <summary>固定样例的普通文本与TableCell混合表达式都转换孔内字段，写回原生源名；格式索引不被子字段消耗。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task TextAndTableFixtureUsesOneCompatibilityPath(TemplateFormat format)
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-interpolated-expressions.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        foreach (var component in report.Pages[0].Bands[0].Components)
        {
            List<string> calls = [];
            var result = new ReportComponentLayoutFactory().Create(component, 0, new() { EvaluateExpression = (expression, _) => { calls.Add(expression); return calls.Count == 1 ? "字面[Rows.Keep] 02" : 2; } }).Content;
            Assert.Equal(new[] { "[$\"字面[Rows.Keep] {[Fields.N]:D2}\"]", "[Fields.N]" }, calls);
            string value = result is TextLayoutContent text ? text.Text : Assert.IsType<TableLayoutContent>(result).Rows[0].Cells[0].Text;
            Assert.Equal("值：字面[Rows.Keep] 02|2.00", value);
        }
        using MemoryStream frx = new(); await new FrxReportTemplateSerializer().WriteAsync(report, frx, new()); frx.Position = 0;
        var xml = XDocument.Load(frx);
        foreach (var node in xml.Descendants().Where(node => node.Name.LocalName is "TextObject" or "TableCell"))
            Assert.Equal("值：[$\"字面[Rows.Keep] {[Rows.N]:D2}\"]|[Rows.N]", (string?)node.Attribute("Text"));
    }
}
