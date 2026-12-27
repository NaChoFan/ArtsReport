using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>显式Excel数字条件须完整保留在原生ODF映射中，不求值改写原数值，不借普通负段推断符号。</summary>
public sealed class OdsNumericConditionTests
{
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";

    /// <summary>六种比较操作符转为规范value()表达式，负原值仍保持float且符号不被取绝对值。</summary>
    /// <param name="input">Excel比较码。</param>
    /// <param name="expected">ODF比较码。</param>
    [Theory]
    [InlineData(">10", ">10")] [InlineData(">=10", ">=10")] [InlineData("<10", "<10")]
    [InlineData("<=10", "<=10")] [InlineData("=10", "=10")] [InlineData("<>10", "!=10")]
    public async Task ComparisonOperatorsRemainNativeWithoutChangingValue(string input, string expected)
    {
        XDocument content = await ExportAsync("[" + input + "]0.0;\"fallback\"", -12.5);
        XElement root = Root(content), map = Assert.Single(root.Elements(Style + "map"));
        Assert.Equal("value()" + expected, map.Attribute(Style + "condition")?.Value);
        Assert.Equal("-12.5", ValueCell(content).Attribute(Office + "value")?.Value); Assert.Equal("float", ValueCell(content).Attribute(Office + "value-type")?.Value);
        Assert.Equal("fallback", root.Element(Number + "text")?.Value); Assert.Equal("1", Target(content, map).Element(Number + "number")?.Attribute(Number + "decimal-places")?.Value);
    }

    /// <summary>条件常量采用不变区域有限double语义，科学/符号/空格被规范，不把原码当公式拼接。</summary>
    /// <param name="input">合法常量写法。</param>
    /// <param name="expected">规范化条件。</param>
    [Theory]
    [InlineData(">= 1.50e2", "value()>=150")] [InlineData("<>-1e-2", "value()!=-0.01")] [InlineData("=+0", "value()=0")]
    public async Task FiniteConditionConstantsAreCultureIndependent(string input, string expected)
    {
        XDocument content = await ExportAsync("[$-407][" + input + "]0.0;[$-407]0.00", 1);
        Assert.Equal(expected, Root(content).Element(Style + "map")?.Attribute(Style + "condition")?.Value);
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(Root(content)));
    }

    /// <summary>两条条件有顺序，只有均不命中才使用默认段；判断针对原始有符号值。</summary>
    /// <param name="value">原数值。</param>
    /// <param name="expectedDecimals">命中样式的小数位，null是文字回退。</param>
    [Theory]
    [InlineData(150, "1")] [InlineData(-12.5, "2")] [InlineData(50, null)]
    public async Task ExplicitConditionsKeepOrderAndFallback(double value, string? expectedDecimals)
    {
        XDocument content = await ExportAsync("[>100]0.0;[<0]0.00;\"other\"", value); XElement root = Root(content);
        Assert.Equal(new[] { "value()>100", "value()<0" }, root.Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
        XElement selected = SelectStyle(content, root, value);
        Assert.Equal(expectedDecimals, selected.Element(Number + "number")?.Attribute(Number + "decimal-places")?.Value);
        if (expectedDecimals is null) Assert.Equal("other", selected.Element(Number + "text")?.Value);
    }

    /// <summary>重叠条件保留原顺序，不能按阈值排序或误选更精确的小数段。</summary>
    [Fact]
    public async Task OverlappingConditionsKeepTheFirstMatchingSection()
    {
        XDocument content = await ExportAsync("[>0]0.0;[>10]0.00;0.000", 20);
        Assert.Equal("1", SelectStyle(content, Root(content), 20).Element(Number + "number")?.Attribute(Number + "decimal-places")?.Value);
    }

    /// <summary>按Calc公开解析规则，省略一/两条件的回退段使用原生General，不能误作显式空段。</summary>
    /// <param name="code">省略回退的格式。</param>
    /// <param name="maps">显式条件数。</param>
    [Theory]
    [InlineData("[>100]0.0", 1)] [InlineData("[>100]0.0;[<0]0.00", 2)]
    public async Task OmittedConditionalFallbackIsNativeGeneral(string code, int maps)
    {
        XDocument content = await ExportAsync(code, 50); XElement root = Root(content);
        Assert.Equal(maps, root.Elements(Style + "map").Count()); Assert.NotNull(root.Element(Number + "number"));
        Assert.Empty(root.Element(Number + "number")!.Attributes()); Assert.Null(root.Element(Number + "text"));
    }

    /// <summary>明确尾分号表示空回退，即使没有数值占位也不能补成General。</summary>
    [Fact]
    public async Task ExplicitEmptyFallbackStaysEmpty()
    {
        XDocument content = await ExportAsync("[>100]0.0;", 50); XElement root = Root(content);
        Assert.Null(root.Element(Number + "number")); Assert.Equal("", root.Element(Number + "text")?.Value);
        Assert.Single(root.Elements(Style + "map"));
    }

    /// <summary>部分显式条件仍保留其他段默认条件，不把未写条件的前段变成无条件抢占。</summary>
    /// <param name="code">只在一段指定条件。</param>
    /// <param name="first">第一段实际条件。</param>
    /// <param name="second">第二段实际条件。</param>
    [Theory]
    [InlineData("0.0;[<0]0.00;0.000", "value()>0", "value()<0")]
    [InlineData("[>100]0.0;0.00;0.000", "value()>100", "value()<0")]
    public async Task ImplicitConditionsAroundExplicitOnesArePreserved(string code, string first, string second)
    {
        XElement root = Root(await ExportAsync(code, 5));
        Assert.Equal(new[] { first, second }, root.Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
    }

    /// <summary>原生General不声明固定小数位；只有条件而省略首段格式时同样补General，颜色不丢失。</summary>
    [Fact]
    public async Task GeneralAndConditionOnlyBodiesAreNativeAutomaticNumbers()
    {
        XElement direct = Root(await ExportAsync("[$-407]General", -1.25)); Assert.Empty(direct.Element(Number + "number")!.Attributes());
        XDocument content = await ExportAsync("[Red][>100]", 150); XElement root = Root(content), selected = Target(content, Assert.Single(root.Elements(Style + "map")));
        Assert.Empty(selected.Element(Number + "number")!.Attributes()); XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", selected.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value);
    }

    /// <summary>区域、颜色、条件顺序可共存，百分比段保持原始比例及同类条件目标。</summary>
    [Fact]
    public async Task ConditionsCoexistWithLocaleColorAndPercent()
    {
        XDocument content = await ExportAsync("[Red][$-409][>=.1]0.0%;[$-409]0.00%", -0.125); XElement root = Root(content);
        Assert.Equal(Number + "percentage-style", root.Name); XElement map = Assert.Single(root.Elements(Style + "map"));
        Assert.Equal("value()>=0.1", map.Attribute(Style + "condition")?.Value); Assert.Equal(root.Name, Target(content, map).Name);
        Assert.Equal("-0.125", ValueCell(content).Attribute(Office + "value")?.Value);
    }

    /// <summary>畸形、重复、非有限、公式或第三段条件不能进入ODF表达式。</summary>
    /// <param name="code">不合法的条件格式。</param>
    [Theory]
    [InlineData("[=>1]0;0")] [InlineData("[>1][<2]0;0")] [InlineData("[>NaN]0;0")]
    [InlineData("[>Infinity]0;0")] [InlineData("[>1e999]0;0")] [InlineData("[>1,2]0;0")]
    [InlineData("[>1+1]0;0")] [InlineData("[>1]0;[<0]0;[=0]0")]
    [InlineData("[>]0;0")] [InlineData("[>=0]0;[Unknown]0")]
    public async Task InvalidConditionsAreRejected(string code) => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, 1));

    /// <summary>无效条件经过FPX和正式文件出口也要保旧，不能写出部分包。</summary>
    [Fact]
    public async Task InvalidConditionPreservesFormalOutputFile()
    {
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, Layout("[>NaN]0.0;0.00", 1), "无效条件合成");
        prepared.Position = 0; using Report report = new(); await report.LoadPreparedAsync(prepared);
        string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-condition-" + Guid.NewGuid().ToString("N") + ".ods");
        try
        {
            await File.WriteAllTextAsync(path, "keep-old"); await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, path));
            Assert.Equal("keep-old", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>读取实际原生映射的比较结果，只验证所声明的规则，不是Office渲染器。</summary>
    private static XElement SelectStyle(XDocument content, XElement root, double value)
    {
        foreach (XElement map in root.Elements(Style + "map"))
        {
            string expression = map.Attribute(Style + "condition")!.Value[7..];
            string op = expression.StartsWith(">=", StringComparison.Ordinal) || expression.StartsWith("<=", StringComparison.Ordinal) || expression.StartsWith("!=", StringComparison.Ordinal) ? expression[..2] : expression[..1];
            double limit = double.Parse(expression[op.Length..], CultureInfo.InvariantCulture);
            bool applies = op switch { ">=" => value >= limit, ">" => value > limit, "<=" => value <= limit, "<" => value < limit, "=" => value == limit, "!=" => value != limit, _ => throw new InvalidDataException() };
            if (applies) return Target(content, map);
        }
        return root;
    }

    /// <summary>条件目标必须是唯一存在且不引用自身的同类数据样式。</summary>
    private static XElement Target(XDocument content, XElement map) => Named(content, map.Attribute(Style + "apply-style-name")!.Value);

    /// <summary>沿实际单元格样式引用寻找被使用的默认数据样式。</summary>
    private static XElement Root(XDocument content) => Named(content, Named(content, ValueCell(content).Attribute(Table + "style-name")!.Value).Attribute(Style + "data-style-name")!.Value);
    /// <summary>所有命名定义均须唯一。</summary>
    private static XElement Named(XDocument content, string name) => content.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>取得唯一带业务原值的锚点。</summary>
    private static XElement ValueCell(XDocument content) => content.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);

    /// <summary>人工准备格式/原值，不执行条件作为脚本或从显示文字猜数。</summary>
    private static ReportLayoutDocument Layout(string code, double value) => new() { Pages = [new() { Width = 120, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), SourceName = "SyntheticCondition", Bounds = new(0, 0, 100, 8), FormatString = code, Content = new TextLayoutContent { Text = "原准备显示", NumericValue = value } }] }] }] };

    /// <summary>回读真实ODS包内容。</summary>
    private static async Task<XDocument> ExportAsync(string code, double value)
    {
        byte[] bytes = (await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code, value) })).Content;
        return OdsPackageTestReader.Read(bytes);
    }
}
