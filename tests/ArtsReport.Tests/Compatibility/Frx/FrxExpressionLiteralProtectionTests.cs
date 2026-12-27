using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Layout;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>字段改写不得改变字符串/注释；三模板往返验证生产FRX读写而不是只验证正则。</summary>
public sealed class FrxExpressionLiteralProtectionTests
{
    /// <summary>普通、逐字、原始字符串与注释原样保留，代码字段正常转换。</summary>
    [Theory]
    [InlineData("F([Rows.N], \"[Rows.N]\")")]
    [InlineData("F([Rows.N], @\"a\"\"[Rows.N]\")")]
    [InlineData("F([Rows.N], \"a\\\"[Rows.N]\")")]
    [InlineData("F([Rows.N], \"\"\"a\"[Rows.N]\"b\"\"\")")]
    [InlineData("F([Rows.N], \"\"\"\"a\"\"\"[Rows.N]\"b\"\"\"\")")]
    [InlineData("F([Rows.N] /* [Rows.N] */)")]
    [InlineData("F([Rows.N] // [Rows.N]\n)")]
    [InlineData("F([Rows.N], '[' /* [Rows.N] */)")]
    [InlineData("F([Rows.N], \"unclosed [Rows.N]")]
    [InlineData("F([Rows.N] /* unclosed [Rows.N]")]
    public void RewriteOnlyCode(string expression)
    {
        string actual = ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "[Fields.N]", StringComparison.Ordinal));
        int index = expression.IndexOf("[Rows.N]", StringComparison.Ordinal);
        Assert.Equal(expression[..index] + "[Fields.N]" + expression[(index + "[Rows.N]".Length)..], actual);
    }

    /// <summary>配对识别也跳过注释和原始字符串内部括号，未闭合保护区不执行尾部。</summary>
    [Theory]
    [InlineData("[F([A] /* ] [B] */)][C]", 2)]
    [InlineData("[F([A] // ] [B]\n)][C]", 2)]
    [InlineData("[F(\"\"\"a\" ] [B]\"b\"\"\")][C]", 2)]
    [InlineData("[F([A] /* unclosed ] [B])][C]", 0)]
    [InlineData("[F(\"\"\"unclosed ] [B])][C]", 0)]
    public void BoundaryUsesSameProtectedRegions(string text, int count)
        => Assert.Equal(count, ReportTextExpressionParser.Find(text).Count);

    /// <summary>实际Roslyn执行转换后的普通/逐字/原始字符串表达式，业务字面量没有被改成字段值。</summary>
    [Theory]
    [InlineData("\"[Rows.N]\" + [Rows.N].ToString()")]
    [InlineData("@\"[Rows.N]\" + [Rows.N].ToString()")]
    [InlineData("\"\"\"[Rows.N]\"\"\" + [Rows.N].ToString()")]
    public async Task ProtectedLiteralExecutesUnchanged(string expression)
    {
        string rewritten = ReportTextExpressionParser.RewriteCode(expression, code => code.Replace("[Rows.N]", "2", StringComparison.Ordinal));
        object? output = await new CSharpReportScriptEngine().ExecuteAsync(rewritten, new() { AllowScriptExecution = true });
        Assert.Equal("[Rows.N]2", output);
    }

    /// <summary>文本与计算列保留字面量，过滤/正文/计算列都使用同一字段恢复规则，参数不改名。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task RoundTripKeepsLiteralsAndCalculatedReferences(TemplateFormat format)
    {
        const string native = "F([Rows.N], \"[Rows.Literal]\", @\"a\"\"[Rows.Verbatim]\", \"\"\"[Rows.Raw]\"\"\") /* [Rows.Comment] */ + [Parameters.P]";
        const string normalized = "F([Fields.N], \"[Rows.Literal]\", @\"a\"\"[Rows.Verbatim]\", \"\"\"[Rows.Raw]\"\"\") /* [Rows.Comment] */ + [Parameters.P]";
        var xml = new XElement("Report", new XElement("Dictionary", new XElement("TableDataSource", new XAttribute("Name", "Rows"), new XAttribute("ReferenceName", "Rows"),
            new XElement("Column", new XAttribute("Name", "N"), new XAttribute("DataType", "System.Decimal")),
            new XElement("CalculatedColumn", new XAttribute("Name", "Calc"), new XAttribute("DataType", "System.String"), new XAttribute("Expression", native)))),
            new XElement("ReportPage", new XAttribute("Name", "P"), new XElement("DataBand", new XAttribute("Name", "D"), new XAttribute("Height", "37.8"), new XAttribute("DataSource", "Rows"), new XAttribute("Filter", native),
                new XElement("TextObject", new XAttribute("Name", "V"), new XAttribute("Text", "[" + native + "]")))));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml.ToString()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        Assert.Equal(normalized, report.Pages[0].Bands[0].FilterExpression);
        Assert.Equal(normalized, report.DataSources[0].Fields.Single(field => field.Name == "Calc").Expression);
        Assert.Equal("[" + normalized + "]", Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]).Expression);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        using MemoryStream frx = new(); await new FrxReportTemplateSerializer().WriteAsync(report, frx, new()); frx.Position = 0;
        var output = XDocument.Load(frx);
        Assert.Equal(native, (string?)Assert.Single(output.Descendants("CalculatedColumn")).Attribute("Expression"));
        Assert.Equal(native, (string?)Assert.Single(output.Descendants("DataBand")).Attribute("Filter"));
        Assert.Equal("[" + native + "]", (string?)Assert.Single(output.Descendants("TextObject")).Attribute("Text"));
    }

    /// <summary>恢复源名称必须按字面值插入，$1不能被正则替换语法解释成捕获组。</summary>
    [Fact]
    public async Task SourceNameDollarIsLiteral()
    {
        var report = new ReportDocument { DataSources = [new() { Name = "Rows$1", Fields = [new() { Name = "Calc", Expression = "[Fields.N] + \"[Fields.Keep]\"" }] }],
            Pages = [new() { Bands = [new() { DataSourceName = "Rows$1", FilterExpression = "[Fields.N] > 0", Components = [new TextObject { Expression = "[Fields.N]" }] }] }] };
        using MemoryStream saved = new(); await new FrxReportTemplateSerializer().WriteAsync(report, saved, new()); saved.Position = 0;
        var xml = XDocument.Load(saved);
        Assert.Equal("[Rows$1.N] + \"[Fields.Keep]\"", (string?)Assert.Single(xml.Descendants("CalculatedColumn")).Attribute("Expression"));
        Assert.Equal("[Rows$1.N] > 0", (string?)Assert.Single(xml.Descendants("DataBand")).Attribute("Filter"));
        Assert.Equal("[Rows$1.N]", (string?)Assert.Single(xml.Descendants("TextObject")).Attribute("Text"));
    }

    /// <summary>固定合成FRX的静态文字、字符串同形字段与后续数字格式经三模板往返后仍不串位。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task FixtureKeepsLiteralAndFormatPosition(TemplateFormat format)
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-expression-literals.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        List<string> calls = [];
        var content = Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (expression, _) => { calls.Add(expression); return calls.Count == 1 ? "[Rows.Keep]" : 1.25m; } }).Content);
        Assert.Equal(new[] { "[IIf([Fields.N] > 0, \"[Rows.Keep]\", @\"[Rows.Keep]\")]", "[Fields.N]" }, calls);
        Assert.Equal("结果：[Rows.Keep]|1.25", content.Text); Assert.True(content.PreserveText); Assert.Null(content.NumericValue);
    }
}
