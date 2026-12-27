using System.Globalization;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Export.Excel.OpenDocument;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export.OpenDocument;

/// <summary>数字格式第四文字段以原生条件单元格样式保留后续编辑语义，不按导出时类型固化显示。</summary>
public sealed class OdsTextFormatTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private const string Numeric = "0.00;(0.00);\"zero\";";

    /// <summary>文字占位、分号、XML文字及转义@分别保留为原生text-content或文字，而非导出器拼接显示。</summary>
    /// <param name="section">第四段。</param>
    /// <param name="expected">原生子项的独立期望。</param>
    [Theory]
    [InlineData("@", "content")]
    [InlineData("\"ID:\"@", "text=ID:|content")]
    [InlineData("\\@@\\@", "text=@|content|text=@")]
    [InlineData("\"A;B<&>\"@\"!\"", "text=A;B<&>|content|text=!")]
    public async Task TextPlaceholdersAndLiteralsRemainNative(string section, string expected)
    {
        XDocument package = await ExportAsync(Numeric + section, new() { Text = "0012" }); XElement data = TextData(package);
        Assert.Equal(Number + "text-style", data.Name);
        Assert.Equal(expected, string.Join('|', data.Elements().Select(element => element.Name == Number + "text-content" ? "content" : "text=" + element.Value)));
        Assert.Same(Common(package), data.Parent); Assert.Null(data.Element(Number + "number"));
    }

    /// <summary>原始文字、前导零与公式样文字保持string，格式指令不能写成table:formula或替换准备正文。</summary>
    /// <param name="value">原文字。</param>
    [Theory]
    [InlineData("0012")] [InlineData("=1+2")] [InlineData("汉<&>😀")]
    public async Task RawStringsRemainUnchanged(string value)
    {
        XDocument package = await ExportAsync(Numeric + "\"ID:\"@", new() { Text = value }); XElement cell = Cell(package);
        Assert.Equal("string", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(value, cell.Element(Text + "p")?.Value);
        Assert.Null(cell.Attribute(Table + "formula")); Assert.Null(cell.Attribute(Office + "value")); Assert.NotNull(TextData(package).Element(Number + "text-content"));
    }

    /// <summary>当前为数字也保存文字条件，编辑为文字后仍有第四段；正负零原值与原数字条件不变。</summary>
    /// <param name="value">当前原始数字。</param>
    [Theory]
    [InlineData(-12.5)] [InlineData(0)] [InlineData(12.5)]
    public async Task NumericValuesKeepAllFutureTextAndNumericRules(double value)
    {
        XDocument package = await ExportAsync(Numeric + "\"ID:\"@", new() { Text = "准备显示", NumericValue = value }); XElement cell = Cell(package), source = CellStyle(package);
        Assert.Equal("float", cell.Attribute(Office + "value-type")?.Value); Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), cell.Attribute(Office + "value")?.Value);
        Assert.Equal("准备显示", cell.Element(Text + "p")?.Value); Assert.Equal(2, NumericData(package).Elements(Style + "map").Count());
        XElement map = Assert.Single(source.Elements(Style + "map"));
        Assert.Equal("of:is-true-formula(ISTEXT([.A1]))", map.Attribute(Style + "condition")?.Value); Assert.Equal("$Page1.$A$1", map.Attribute(Style + "base-cell-address")?.Value);
        XElement applied = Named(package, map.Attribute(Style + "apply-style-name")!.Value);
        Assert.Same(Common(package), applied.Parent); Assert.Equal(source.Name, applied.Name); Assert.Equal("table-cell", applied.Attribute(Style + "family")?.Value);
        Assert.NotSame(source, applied); Assert.Empty(applied.Elements(Style + "map")); Assert.Equal(Number + "text-style", TextData(package).Name);
    }

    /// <summary>强制文本优先于数字原值，仍保留字符串原文和可编辑文字占位。</summary>
    [Fact]
    public async Task PreserveTextKeepsStringType()
    {
        XDocument package = await ExportAsync(Numeric + "@", new() { Text = "0012", NumericValue = 12, PreserveText = true });
        Assert.Equal("string", Cell(package).Attribute(Office + "value-type")?.Value); Assert.Null(Cell(package).Attribute(Office + "value")); Assert.NotNull(TextData(package).Element(Number + "text-content"));
    }

    /// <summary>明确空第四段隐藏文字显示但不删除原始string。</summary>
    [Fact]
    public async Task ExplicitEmptyTextSectionIsEmptyNativeStyle()
    {
        XDocument package = await ExportAsync(Numeric, new() { Text = "原文字" }); XElement text = TextData(package);
        Assert.Equal("", Assert.Single(text.Elements(Number + "text")).Value); Assert.Empty(text.Elements(Number + "text-content")); Assert.Equal("原文字", Cell(package).Element(Text + "p")?.Value);
    }

    /// <summary>引号内的@是固定标签，不变成读取单元格内容的占位。</summary>
    [Fact]
    public async Task QuotedAtSignIsLiteral()
    {
        XElement text = TextData(await ExportAsync(Numeric + "\"@\"", new() { Text = "原文字" }));
        Assert.Equal("@", text.Element(Number + "text")?.Value); Assert.Empty(text.Elements(Number + "text-content"));
    }

    /// <summary>数据颜色与区域保留，条件目标复制实际格字体/底色/边线，不因格式分支丢失外观属性。</summary>
    [Fact]
    public async Task TextLocaleColorAndCellAppearanceArePreserved()
    {
        XDocument package = await ExportAsync(Numeric + "[Red][$-407]\"ID:\"@", new() { Text = "原文字" }); XElement text = TextData(package);
        Assert.Equal("de-DE", OdsPackageTestReader.CultureName(text)); Assert.Null(text.Attribute(Number + "rfc-language-tag"));
        XNamespace fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
        Assert.Equal("#FF0000", text.Element(Style + "text-properties")?.Attribute(fo + "color")?.Value);
        XElement source = CellStyle(package), applied = Named(package, source.Element(Style + "map")!.Attribute(Style + "apply-style-name")!.Value);
        Assert.True(XNode.DeepEquals(source.Element(Style + "table-cell-properties"), applied.Element(Style + "table-cell-properties")));
        Assert.True(XNode.DeepEquals(source.Element(Style + "text-properties"), applied.Element(Style + "text-properties")));
    }

    /// <summary>表格格通过同一格式目录得到文字条件，不引入表格专用格式算法。</summary>
    [Fact]
    public async Task TableCellUsesTheSameTextSection()
    {
        ReportLayoutDocument layout = Layout(Numeric + "@", new() { Text = "不用" });
        layout.Pages[0].Bands[0].Components[0].Content = new TableLayoutContent { ColumnWidths = [100], Rows = [new() { Height = 8, Cells = [new() { Text = "0012", FormatString = Numeric + "@" }] }] };
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        Assert.NotNull(TextData(package).Element(Number + "text-content")); Assert.Equal("0012", Cell(package).Element(Text + "p")?.Value);
    }

    /// <summary>不同页、不同格位置保留相对当前格的类型公式及稳定基准，不按导出时字符串值固化。</summary>
    [Fact]
    public async Task RelativeTextConditionIsSharedAcrossPagesAndOffsets()
    {
        ReportLayoutDocument layout = Layout(Numeric + "@", new() { Text = "第一页" });
        ReportLayoutPage second = Layout(Numeric + "@", new() { Text = "第二页" }).Pages[0]; second.Bands[0].Components[0].Bounds = new(10, 20, 100, 8); layout.Pages.Add(second);
        XDocument package = OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = layout })).Content);
        XElement[] cells = package.Descendants(Table + "table-cell").Where(element => element.Attribute(Office + "value-type") is not null).ToArray(); Assert.Equal(2, cells.Length);
        Assert.Single(cells.Select(cell => cell.Attribute(Table + "style-name")!.Value).Distinct());
        Assert.Equal(2, package.Descendants(Table + "table").Count()); Assert.Single(package.Descendants(Number + "text-style"));
        XElement map = Named(package, cells[0].Attribute(Table + "style-name")!.Value).Element(Style + "map")!;
        Assert.Equal("$Page1.$A$1", map.Attribute(Style + "base-cell-address")?.Value); Assert.Contains("[.A1]", map.Attribute(Style + "condition")!.Value);
    }

    /// <summary>正式Prepare/Report流出口保留原字符串、第四段和已有准备快照。</summary>
    [Fact]
    public async Task FormalPrepareAndStreamKeepEditableTextRule()
    {
        using Report report = new(); await report.LoadContentAsync("""
            {"parameters":[{"name":"Code"}],"pages":[{"bands":[{"kind":"ReportTitle","height":20,"components":[{"$type":"text","width":100,"height":10,"expression":"[Parameters.Code]","formatString":"0.00;(0.00);0.00;\"ID:\"@"}]}]}]}
            """, "text-format.json");
        report.SetParameter("Code", "00123"); await report.PrepareAsync(); var snapshot = report.PreparedPages;
        using MemoryStream output = new(); await report.ExportAsync(RenderFormat.Ods, output); XDocument package = OdsPackageTestReader.Read(output.ToArray());
        Assert.Equal("00123", Cell(package).Element(Text + "p")?.Value); Assert.NotNull(TextData(package).Element(Number + "text-content")); Assert.Same(snapshot, report.PreparedPages);
    }

    /// <summary>无效文字段必须完整拒绝，不因前三数字段合法就静默丢弃未知内容。</summary>
    /// <param name="section">无效或不支持的第四段。</param>
    [Theory]
    [InlineData("[>0]@")] [InlineData("[Unknown]@")] [InlineData("0.00")] [InlineData("@;extra")]
    [InlineData("\"broken")] [InlineData("@\\")] [InlineData("[Red][Blue]@")] [InlineData("*_@")]
    public async Task InvalidTextSectionIsRejected(string section)
        => await Assert.ThrowsAsync<ReportRenderingException>(() => ExportAsync(Numeric + section, new() { Text = "保留" }));

    /// <summary>正式FPX/文件出口在文字后段失败时保旧，不能提交只含合法数字前段的部分包。</summary>
    [Fact]
    public async Task InvalidTextSectionPreservesFormalFile()
    {
        using MemoryStream prepared = new(); await new FpxPreparedLayoutWriter().WriteAsync(prepared, Layout(Numeric + "[Unknown]@", new() { Text = "保留" }), "文字无效后段"); prepared.Position = 0;
        using Report report = new(); await report.LoadPreparedAsync(prepared); string path = Path.Combine(Path.GetTempPath(), "ArtsReport-ods-text-" + Guid.NewGuid().ToString("N") + ".ods");
        try { await File.WriteAllTextAsync(path, "keep-old"); await Assert.ThrowsAsync<ReportRenderingException>(() => report.ExportAsync(RenderFormat.Ods, path)); Assert.Equal("keep-old", await File.ReadAllTextAsync(path)); }
        finally { File.Delete(path); }
    }

    /// <summary>从实际业务锚点取得默认格样式。</summary>
    private static XElement CellStyle(XDocument package) => Named(package, Cell(package).Attribute(Table + "style-name")!.Value);
    /// <summary>沿条件目标格样式取得原生文字数据定义，不能直接把不同类数据根互相映射。</summary>
    private static XElement TextData(XDocument package) => Named(package, Named(package, CellStyle(package).Element(Style + "map")!.Attribute(Style + "apply-style-name")!.Value).Attribute(Style + "data-style-name")!.Value);
    /// <summary>读取默认数字格式，保留其既有正负零映射。</summary>
    private static XElement NumericData(XDocument package) => Named(package, CellStyle(package).Attribute(Style + "data-style-name")!.Value);
    /// <summary>读取真实公共作用域。</summary>
    private static XElement Common(XDocument package) => package.Root!.Element(Office + "document-styles")!.Element(Office + "styles")!;
    /// <summary>按唯一名称解析跨部件定义。</summary>
    private static XElement Named(XDocument package, string name) => package.Descendants().Single(element => element.Attribute(Style + "name")?.Value == name);
    /// <summary>取得唯一有类型业务格。</summary>
    private static XElement Cell(XDocument package) => package.Descendants(Table + "table-cell").Single(element => element.Attribute(Office + "value-type") is not null);
    /// <summary>合成准备布局，文字/数字类型来自原值声明，不作字符串猜数。</summary>
    private static ReportLayoutDocument Layout(string code, TextLayoutContent value) => new() { Pages = [new() { Width = 140, Height = 100, Bands = [new() { Components = [new()
    { ComponentKind = nameof(TextObject), Bounds = new(0, 0, 100, 8), FormatString = code, Content = value, Bold = true, Background = "#FFFFCC", BorderLines = ReportBorderLines.All }] }] }] };
    /// <summary>读取正式导出器输出的两个真实XML部件。</summary>
    private static async Task<XDocument> ExportAsync(string code, TextLayoutContent value) => OdsPackageTestReader.Read((await new OdsReportExporter().RenderAsync(new() { LayoutDocument = Layout(code, value) })).Content);
}
