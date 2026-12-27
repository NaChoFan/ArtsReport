using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>混合单位不能改写原值或丢失完整正负段上下文，格级条件必须指向同族公共目标。</summary>
public sealed class OdsMixedUnitFormatTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    /// <summary>独立读取声明的格条件与完整数据格式上下文，核对普通/百分比的比例、正负零及真实负段判定。</summary>
    /// <param name="code">Excel输入代码。</param>
    /// <param name="value">原始比例/数字。</param>
    /// <param name="expected">事先确定的显示结果；探针不是Office渲染器。</param>
    [Theory]
    [InlineData("0.0%;(0.00)", 0.125, "12.5%")]
    [InlineData("0.0%;(0.00)", -0.126, "(0.13)")]
    [InlineData("0.0%;(0.00)", 0, "0.0%")]
    [InlineData("0.00;(0.0%)", -0.125, "(12.5%)")]
    [InlineData("0.0%;(0.00);\"zero\"", 0.125, "12.5%")]
    [InlineData("0.0%;(0.00);\"zero\"", -0.126, "(0.13)")]
    [InlineData("0.0%;(0.00);\"zero\"", 0, "zero")]
    [InlineData("[<0](0.0%);0.00", -0.125, "(12.5%)")]
    [InlineData("[<=0](0.0%);[>0]0.00;\"zero\"", -0.125, "(12.5%)")]
    [InlineData("[>=0]0.0%;(0.00)", -0.126, "(0.13)")]
    [InlineData("[<10]0.0%;0.00", -0.125, "-12.5%")]
    [InlineData("[>100]0.0%;[<0]0.00;\"other\"", -0.126, "-0.13")]
    [InlineData("[>100]0.0%;[<0]0.00;\"other\"", 50, "other")]
    [InlineData("[>0]0.0%;[<0](0.00);\"zero\"", -0.126, "(0.13)")]
    [InlineData("[>0]0.0%;[>10]0.00;0.000", 20, "2000.0%")]
    [InlineData("[<>0]0.0%;0.00", -0.125, "-12.5%")]
    [InlineData("0.0\\%;0.0%", 0.125, "0.1%")]
    [InlineData("0.0\\%;0.0%", -0.125, "12.5%")]
    [InlineData("0.0,%;(#,##0.00)", 1250, "125.0%")]
    [InlineData("0.0,%;(#,##0.00)", -1250, "(1,250.00)")]
    [InlineData("[>0]0.0%;0.00", 0, "0.00")]
    [InlineData("[>0]0.0%;0.00", -0.126, "-0.13")]
    [InlineData("[>0]0.0;0.00", 0, "0.00")]
    public async Task MixedUnitsRetainNativeSelectionAndSignContext(string code, double value, string expected)
    {
        XDocument package = await ExportAsync(code, new() { Text = "原准备显示", NumericValue = value });
        Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), Cell(package).Attribute(Office + "value")?.Value);
        Assert.Equal("原准备显示", Cell(package).Element(Text + "p")?.Value); Assert.Equal(expected, Probe(package, value));
        ValidateReferences(package);
    }

    /// <summary>导出器不为混合单位乘百分之一/一百，不预计算极值或丢弃符号。</summary>
    /// <param name="value">IEEE有限原始数值。</param>
    [Theory]
    [InlineData(double.Epsilon)] [InlineData(double.MaxValue)] [InlineData(double.MinValue)] [InlineData(-1e-200)]
    public async Task ExtremeRatiosRemainExactFloats(double value)
    {
        XDocument package = await ExportAsync("0.0%;0.00", new() { Text = "原准备显示", NumericValue = value });
        Assert.Equal("float", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), Cell(package).Attribute(Office + "value")?.Value);
        Assert.Null(Cell(package).Attribute(Table + "formula"));
    }

    /// <summary>每个单位投影都保存原条件和所有段的位置，其他单位只以同类空显示占位，不能退化成无条件单段。</summary>
    [Fact]
    public async Task EachProjectionKeepsCompleteOriginalConditions()
    {
        XDocument package = await ExportAsync("[>100]0.0%;[<0](0.00);\"other\"", new() { Text = "原", NumericValue = -1 });
        XElement source = CellStyle(package); Assert.Equal(2, source.Elements(Style + "map").Count());
        List<XElement> projections = [Named(package, source.Attribute(Style + "data-style-name")!.Value)];
        projections.AddRange(source.Elements(Style + "map").Select(map => Named(package, Named(package, map.Attribute(Style + "apply-style-name")!.Value).Attribute(Style + "data-style-name")!.Value)));
        foreach (XElement projection in projections)
            Assert.Equal(new[] { "value()>100", "value()<0" }, projection.Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
        Assert.Contains(projections, projection => projection.Name == Number + "percentage-style"); Assert.Contains(projections, projection => projection.Name == Number + "number-style");
        ValidateReferences(package);
    }

    /// <summary>Calc将双段的单独&gt;0归并为&gt;=0；必须以显式互补条件保存零值回退和原负号角色。</summary>
    /// <param name="code">普通或混合单位的严格正阈值代码。</param>
    [Theory]
    [InlineData("[>0]0.0%;0.00")] [InlineData("[>0]0.0;0.00")] [InlineData("[>0]0.00;0.0%")]
    public async Task StrictPositiveThresholdKeepsAnExplicitZeroFallback(string code)
    {
        XDocument package = await ExportAsync(code, new() { Text = "零", NumericValue = 0 });
        XElement[] roots = package.Descendants().Where(element => element.Name.Namespace == Number && element.Elements(Style + "map").Any()).ToArray(); Assert.NotEmpty(roots);
        foreach (XElement root in roots)
            Assert.Equal(new[] { "value()>0", "value()<=0" }, root.Elements(Style + "map").Select(map => map.Attribute(Style + "condition")!.Value));
        ValidateReferences(package);
    }

    /// <summary>百分比条件省略的回退为General，不能变成百分比或空显示；原始负数在任意阈值下保留符号。</summary>
    /// <param name="value">未命中条件的值。</param>
    /// <param name="expected">General显示。</param>
    [Theory]
    [InlineData(50, "50")] [InlineData(-0.125, "-0.125")]
    public async Task OmittedPercentFallbackIsOrdinaryGeneral(double value, string expected)
    {
        XDocument package = await ExportAsync("[>100]0.0%", new() { Text = "原", NumericValue = value });
        Assert.Equal(expected, Probe(package, value)); XElement active = ActiveNumeric(package, value).Selected;
        Assert.Equal(Number + "number-style", active.Name); Assert.Empty(active.Element(Number + "number")!.Attributes());
    }

    /// <summary>第四文字条件优先且数字谓词限真实数值，前导零/公式样文字不被混合单位抢占。</summary>
    /// <param name="value">原始字符串。</param>
    [Theory]
    [InlineData("0012")] [InlineData("=1+2")]
    public async Task FourthTextConditionCoexistsWithNumericUnitRules(string value)
    {
        XDocument package = await ExportAsync("0.0%;(0.00);\"zero\";\"ID:\"@", new() { Text = value }); XElement source = CellStyle(package);
        Assert.Equal("string", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Equal(value, Cell(package).Element(Text + "p")?.Value);
        Assert.Equal(3, source.Elements(Style + "map").Count()); Assert.Contains("ISTEXT", source.Elements(Style + "map").First().Attribute(Style + "condition")!.Value);
        XElement target = Named(package, source.Elements(Style + "map").First().Attribute(Style + "apply-style-name")!.Value);
        Assert.Equal(Number + "text-style", Named(package, target.Attribute(Style + "data-style-name")!.Value).Name); ValidateReferences(package);
    }

    /// <summary>实际命中的数值段保留其自身区域、颜色及小数规则，不能被另一个单位段覆盖。</summary>
    [Fact]
    public async Task MixedSectionsPreservePerSectionLocaleAndColor()
    {
        XDocument package = await ExportAsync("[Red][$-409]0.0%;[$-407](0.000)", new() { Text = "原", NumericValue = 0.125 });
        XElement positive = ActiveNumeric(package, 0.125).Selected, negative = ActiveNumeric(package, -0.126).Selected;
        Assert.Equal("en-US", OdsPackageTestReader.CultureName(positive)); Assert.Equal("de-DE", OdsPackageTestReader.CultureName(negative));
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", positive.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value); Assert.Equal("3", negative.Element(Number + "number")?.Attribute(Number + "decimal-places")?.Value);
    }

    /// <summary>科学/百分比混合保留各自合法元素，不把scientific-number放进percentage-style。</summary>
    [Fact]
    public async Task ScientificAndPercentKeepTheirLegalRoots()
    {
        XDocument package = await ExportAsync("0.00E+00;0.0%", new() { Text = "原", NumericValue = 12200000 });
        Assert.NotNull(ActiveNumeric(package, 12200000).Selected.Element(Number + "scientific-number"));
        Assert.Equal(Number + "percentage-style", ActiveNumeric(package, -0.125).Selected.Name);
        Assert.DoesNotContain(package.Descendants(Number + "percentage-style"), element => element.Element(Number + "scientific-number") is not null); ValidateReferences(package);
    }

    /// <summary>表格格继续委托同一格式规划，原比例保持，不写单元格公式。</summary>
    [Fact]
    public async Task TableCellUsesMixedUnitPlan()
    {
        ReportLayoutDocument layout = Layout("0.0%;(0.00)", new() { Text = "不用" }); layout.Pages[0].Bands[0].Components[0].Content = new TableLayoutContent
        { ColumnWidths = [100], Rows = [new() { Height = 8, Cells = [new() { Text = "原表格", NumericValue = -0.126, FormatString = "0.0%;(0.00)" }] }] };
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Equal("(0.13)", Probe(package, -0.126)); Assert.Equal("-0.126", Cell(package).Attribute(Office + "value")?.Value);
    }

    /// <summary>完整格条件跨页共享并保留相对当前格基准，所有目标无递归映射。</summary>
    [Fact]
    public async Task MixedUnitRulesAreSharedAcrossPages()
    {
        ReportLayoutDocument layout = Layout("0.0%;(0.00)", new() { Text = "原", NumericValue = -0.126 });
        ReportLayoutPage second = Layout("0.0%;(0.00)", new() { Text = "原二", NumericValue = 0.125 }).Pages[0]; second.Bands[0].Components[0].Bounds = new(10, 20, 100, 8); layout.Pages.Add(second);
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.Single(package.Descendants(Table + "table-cell").Where(element => element.Attribute(Office + "value-type") is not null).Select(element => element.Attribute(Table + "style-name")!.Value).Distinct());
        ValidateReferences(package);
    }

    /// <summary>正式Prepare/流出口保留显式混合导出码及准备快照，显示与导出样式不被混为一体。</summary>
    [Fact]
    public async Task FormalPrepareKeepsRawRatioAndSnapshot()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Amount"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","width":100,"height":10,"expression":"[Parameters.Amount]","valueFormat":{"kind":"Custom","format":"N3"},"formatString":"0.0%;(0.00)"}]}]}]}
            """, "mixed-units.json");
        report.SetParameter("Amount", -0.126); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument package = OdsPackageTestReader.Read(output.ToArray());
        Assert.Equal("-0.126", Cell(package).Attribute(Office + "value")?.Value); Assert.Equal("(0.13)", Probe(package, -0.126)); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>混合管线不得放松原有畸形、未知指令、非法第三条件及科学百分比拒绝规则。</summary>
    /// <param name="code">无效代码。</param>
    [Theory]
    [InlineData("0.0%;[Unknown]0.00")] [InlineData("0.0%;0.00\\")] [InlineData("0.0%%;0.00")]
    [InlineData("0.0E+00%;0.00")] [InlineData("[>NaN]0.0%;0.00")]
    [InlineData("[>0]0.0%;[<0]0.00;[=0]0.00")] [InlineData("0.0%;0.00;0.0.0")]
    [InlineData("0.0%;0.00;0.00;[>0]@")]
    public async Task InvalidMixedCodeStillRejectsAllSections(string code)
        => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(code, new() { Text = "保留", NumericValue = 1 }));

    /// <summary>正式FPX/文件出口后段失败保旧，不提交部分混合格式包。</summary>
    [Fact]
    public async Task InvalidMixedTailPreservesFormalFile()
    {
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, Layout("0.0%;[Unknown]0.00", new() { Text = "保留", NumericValue = 1 }), "混合无效后段"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared); string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-mixed-" + Guid.NewGuid().ToString("N") + ".ods");
        try { await File.WriteAllTextAsync(path, "keep-old"); await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, path)); Assert.Equal("keep-old", await File.ReadAllTextAsync(path)); }
        finally { File.Delete(path); }
    }

    /// <summary>独立解释所声明的固定小数和Calc负段角色；不重用产品规划代码，不是Office渲染器。</summary>
    private static string Probe(XDocument package, double value)
    {
        var active = ActiveNumeric(package, value); XElement data = active.Selected; XElement? number = data.Element(Number + "number");
        Assert.Null(data.Element(Number + "scientific-number")); bool magnitude = false;
        var first = active.Conditions.Length > 0 ? ParseCondition(active.Conditions[0]) : ("", 0d);
        var second = active.Conditions.Length > 1 ? ParseCondition(active.Conditions[1]) : ("", 0d);
        if (first.Item2 == 0 && second.Item2 == 0)
        {
            if (active.Index == 1) magnitude = first.Item1 == ">=" && second.Item1 == "" || first.Item1 == ">" && second.Item1 == "<" || first.Item1 == "" && second.Item1 == "";
            if (active.Index == 0) magnitude = first.Item1 == "<" && second.Item1 is ">" or "=" or ">=" or "" || first.Item1 == "<=" && second.Item1 is "" or ">";
        }
        StringBuilder result = new();
        foreach (XElement item in data.Elements())
        {
            if (item.Name == Number + "text") result.Append(item.Value);
            if (item.Name != Number + "number") continue;
            double display = Math.Abs(value) / ((double?)item.Attribute(Number + "display-factor") ?? 1) * (data.Name == Number + "percentage-style" ? 100 : 1);
            CultureInfo culture = OdsPackageTestReader.CultureName(data) is string name ? CultureInfo.GetCultureInfo(name) : CultureInfo.InvariantCulture;
            int? decimals = (int?)item.Attribute(Number + "decimal-places");
            result.Append(display.ToString(decimals is null ? "G" : (item.Attribute(Number + "grouping")?.Value == "true" ? "N" : "F") + decimals, culture));
        }
        return (number is not null && value < 0 && !magnitude ? "-" : "") + result;
    }

    /// <summary>先选择格级单位目标，再选择其完整同类数据格式段，返回原条件供独立符号核对。</summary>
    private static (XElement Selected, int Index, string[] Conditions) ActiveNumeric(XDocument package, double value)
    {
        XElement style = CellStyle(package);
        foreach (XElement map in style.Elements(Style + "map"))
        {
            string expression = map.Attribute(Style + "condition")!.Value;
            if (expression.Contains("ISTEXT", StringComparison.Ordinal)) continue;
            Match parsed = Regex.Match(expression, @"^of:is-true-formula\(AND\(ISNUMBER\(\[\.A1\]\);\[\.A1\]([<>=]+)([-+0-9.Ee]+)\)\)$"); Assert.True(parsed.Success, expression);
            if (Compare(value, parsed.Groups[1].Value, double.Parse(parsed.Groups[2].Value, CultureInfo.InvariantCulture))) { style = Named(package, map.Attribute(Style + "apply-style-name")!.Value); break; }
        }
        XElement root = Named(package, style.Attribute(Style + "data-style-name")!.Value); XElement[] maps = root.Elements(Style + "map").ToArray();
        string[] conditions = maps.Select(map => map.Attribute(Style + "condition")!.Value).ToArray();
        for (int index = 0; index < maps.Length; index++)
        {
            var condition = ParseCondition(conditions[index]);
            if (Compare(value, condition.Operator, condition.Limit)) return (Named(package, maps[index].Attribute(Style + "apply-style-name")!.Value), index, conditions);
        }
        return (root, maps.Length, conditions);
    }

    /// <summary>只解释标准有限value()比较，不接受测试未覆盖的任意表达式。</summary>
    private static (string Operator, double Limit) ParseCondition(string expression)
    {
        Match match = Regex.Match(expression, @"^value\(\)([<>=!]+)([-+0-9.Ee]+)$"); Assert.True(match.Success, expression);
        return (match.Groups[1].Value, double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }
    /// <summary>标准比较的独立数学结果；OpenFormula使用&lt;&gt;，数据条件使用!=。</summary>
    private static bool Compare(double value, string operation, double limit) => operation switch
    { ">" => value > limit, ">=" => value >= limit, "<" => value < limit, "<=" => value <= limit, "=" => value == limit, "!=" or "<>" => value != limit, _ => throw new InvalidDataException(operation) };

    /// <summary>所有映射目标必须为公共同类定义；格目标同族且无递归，数据根不能跨普通/百分比引用。</summary>
    private static void ValidateReferences(XDocument package)
    {
        XElement common = package.Root!.Element(Office + "document-styles")!.Element(Office + "styles")!;
        foreach (XElement map in package.Descendants(Style + "map"))
        {
            XElement target = Named(package, map.Attribute(Style + "apply-style-name")!.Value); Assert.Same(common, target.Parent); Assert.Equal(map.Parent!.Name, target.Name); Assert.NotSame(map.Parent, target);
            if (target.Name == Style + "style")
            {
                Assert.Equal("table-cell", target.Attribute(Style + "family")?.Value); Assert.Empty(target.Elements(Style + "map"));
                Assert.Equal("$Page1.$A$1", map.Attribute(Style + "base-cell-address")?.Value);
            }
        }
    }
    /// <summary>取得实际默认格定义。</summary>
    private static XElement CellStyle(XDocument package) => Named(package, Cell(package).Attribute(Table + "style-name")!.Value);
    /// <summary>取得唯一有类型业务格。</summary>
    private static XElement Cell(XDocument package) => package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
    /// <summary>唯一名称解析跨部件定义。</summary>
    private static XElement Named(XDocument package, string name) => package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>合成准备布局，实际NumericValue和Text保持分离。</summary>
    private static ReportLayoutDocument Layout(string code, TextLayoutContent value) => new() { Pages = [new() { Width = 140, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = code, Content = value }] }] }] };
    /// <summary>生成真实包后保留两个文档的原始作用域进行查询。</summary>
    private static async Task<XDocument> ExportAsync(string code, TextLayoutContent value) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code, value) })).Content);
}
