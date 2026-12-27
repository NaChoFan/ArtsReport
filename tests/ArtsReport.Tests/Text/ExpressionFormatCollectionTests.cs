using ArtsReport.Tests.Export.Excel;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Text;

/// <summary>原生多占位格式顺序、第一项回退、空隐藏占位与三格式保存回归。</summary>
public sealed class ExpressionFormatCollectionTests
{
    /// <summary>三个入口与三模板格式组合。</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (string type in new[] { "TextObject", "CellularTextObject", "TableCell" })
            foreach (TemplateFormat format in new[] { TemplateFormat.Json, TemplateFormat.Xml, TemplateFormat.Frx }) yield return [type, format];
    }

    /// <summary>按出现顺序独立格式化，额外表达式回退第一项；General位置不继承数字策略。</summary>
    [Theory, MemberData(nameof(Cases))]
    public async Task NativeCollectionRoundTripKeepsOrderAndFallback(string type, TemplateFormat format)
    {
        string formats = "<Formats><NumberFormat UseLocale=\"false\" DecimalDigits=\"2\" DecimalSeparator=\".\" GroupSeparator=\",\"/><DateFormat Format=\"yyyy-MM-dd\"/><BooleanFormat TrueText=\"是\" FalseText=\"否\"/><GeneralFormat/></Formats>";
        using var input = Input(Source(type, "[Rows.N]|[Rows.D]|[Rows.B]|[Rows.S]|[Rows.N]", formats));
        ReportLoadOptions load = new() { RejectUnsupportedContent = true }; var report = await new FrxReportTemplateSerializer().ReadAsync(input, load); Assert.Empty(load.Diagnostics);
        IReportTemplateSerializer serializer = Serializer(format);
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new());
        if (format == TemplateFormat.Frx)
        {
            saved.Position = 0; var xml = XDocument.Load(saved); var collection = Assert.Single(xml.Descendants("Formats"));
            Assert.Equal(new[] { "NumberFormat", "DateFormat", "BooleanFormat", "GeneralFormat" }, collection.Elements().Select(item => item.Name.LocalName));
            Assert.Equal("yyyy-MM-dd", (string?)collection.Element("DateFormat")!.Attribute("Format"));
        }
        saved.Position = 0; report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var model = report.Pages[0].Bands[0].Components[0]; var additional = model is TableObject table ? table.Rows[0].Cells[0].AdditionalFormats : ((TextObject)model).AdditionalFormats;
        Assert.Equal(3, additional.Count); Assert.Equal("yyyy-MM-dd", additional[0].ValueFormat!.Format); Assert.Equal("是", additional[1].ValueFormat!.TrueText); Assert.Null(additional[2].ValueFormat); Assert.Null(additional[2].NumberFormat);
        int calls = 0;
        var result = new ReportComponentLayoutFactory().Create(model, 0, new() { EvaluateExpression = (expression, _) => { calls++; return expression switch { "[Rows.N]" or "[Fields.N]" => 1.25m, "[Rows.D]" or "[Fields.D]" => new DateTime(2024, 5, 20), "[Rows.B]" or "[Fields.B]" => true, _ => "=2+2" }; } });
        string actual = result.Content is TextLayoutContent content ? content.Text : Assert.IsType<TableLayoutContent>(result.Content).Rows[0].Cells[0].Text;
        Assert.Equal("1.25|2024-05-20|是|=2+2|1.25", actual); Assert.Equal(5, calls);
        if (result.Content is TextLayoutContent text) { Assert.True(text.PreserveText); Assert.Null(text.NumericValue); Assert.Null(text.DateTimeValue); }
        else Assert.True(Assert.IsType<TableLayoutContent>(result.Content).Rows[0].Cells[0].PreserveText);
    }

    /// <summary>空值/隐藏值仍消耗格式位置，原值隐藏先于当前策略，禁用表达式不求值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void EmptyAndHiddenStillConsumePosition(bool hidden)
    {
        TextObject source = new() { Text = "[A]|[B]|[C]", NullValue = "空", HideValue = hidden ? "True" : "", NumberFormat = new() { UseLocale = false, DecimalDigits = 2 },
            AdditionalFormats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是" } }] };
        int calls = 0; var options = new ReportLayoutOptions { EvaluateExpression = (expression, _) => { calls++; return expression == "[A]" ? (hidden ? true : null) : expression == "[B]" ? true : 1.25m; } };
        var result = new ReportComponentLayoutFactory().Create(source, 0, options); Assert.Equal(hidden ? "||1.25" : "空|是|1.25", Assert.IsType<TextLayoutContent>(result.Content).Text); Assert.Equal(3, calls);
        calls = 0; source.AllowExpressions = false; Assert.Equal(source.Text, Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(source, 0, options).Content).Text); Assert.Equal(0, calls);
    }

    /// <summary>明确单Expression只使用第一项，非法未使用位置也在求值前拒绝，不隐藏配置错误。</summary>
    [Fact]
    public void PureExpressionAndInvalidUnusedPositionHaveClearBoundary()
    {
        TextObject source = new() { Expression = "[V]", NumberFormat = new() { UseLocale = false, DecimalDigits = 2 }, AdditionalFormats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean } }] };
        var factory = new ReportComponentLayoutFactory(); int calls = 0; var options = new ReportLayoutOptions { EvaluateExpression = (_, _) => { calls++; return 1.25m; } };
        var content = Assert.IsType<TextLayoutContent>(factory.Create(source, 0, options).Content); Assert.Equal("1.25", content.Text); Assert.Equal(1.25, content.NumericValue);
        source.AdditionalFormats[0].NumberFormat = new(); calls = 0; Assert.Throws<ReportLayoutException>(() => factory.Create(source, 0, options)); Assert.Equal(0, calls);
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Components = [source] }] }] };
        Assert.Contains(new ArtsReport.Designer.Abstractions.ReportTemplateValidator().Validate(report), issue => issue.Code == "EXPRESSION_FORMAT_INVALID" && issue.Path.Contains("表达式格式[1]", StringComparison.Ordinal));
    }

    /// <summary>集合未知类型/属性/嵌套/重复/空结构不能静默抹平，宽松保留错误位置数量。</summary>
    [Theory]
    [InlineData("<Formats><PluginFormat/><BooleanFormat/></Formats>")]
    [InlineData("<Formats><DateFormat Format=\"d\" Plugin=\"x\"/></Formats>")]
    [InlineData("<Formats><NumberFormat><Unknown/></NumberFormat></Formats>")]
    [InlineData("<Formats/><Formats><GeneralFormat/></Formats>")]
    [InlineData("<Formats/>")]
    [InlineData("<Formats><GeneralFormat>plugin</GeneralFormat></Formats>")]
    [InlineData("<Formats>plugin<GeneralFormat/></Formats>")]
    public async Task UnsupportedCollectionCannotPassStrictImport(string collection)
    {
        string xml = Source("TextObject", "[V]", collection); using var strict = Input(xml);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(strict, new() { RejectUnsupportedContent = true }));
        using var loose = Input(xml); ReportLoadOptions options = new(); var model = await new FrxReportTemplateSerializer().ReadAsync(loose, options);
        Assert.Contains(options.Diagnostics, item => item.Code == "FRX_TEXT_FORMAT_UNSUPPORTED");
        if (collection.Contains("PluginFormat", StringComparison.Ordinal)) Assert.Single(Assert.IsType<TextObject>(model.Pages[0].Bands[0].Components[0]).AdditionalFormats);
    }

    /// <summary>表格/Matrix共享复制保存每个位置的独立策略，修改副本不影响源值和其他格。</summary>
    [Fact]
    public void CellCopyDoesNotSharePositionFormats()
    {
        TableCell source = new() { AdditionalFormats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是" } }, new() { NumberFormat = new() { DecimalDigits = 3 } }] };
        TableCell target = new(); typeof(DesignerState).GetMethod("CopyTableCellContentAndStyle", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [source, target]);
        Assert.NotSame(source.AdditionalFormats, target.AdditionalFormats); Assert.NotSame(source.AdditionalFormats[0].ValueFormat, target.AdditionalFormats[0].ValueFormat);
        target.AdditionalFormats[0].ValueFormat!.TrueText = "改"; target.AdditionalFormats[1].NumberFormat!.DecimalDigits = 0;
        Assert.Equal("是", source.AdditionalFormats[0].ValueFormat!.TrueText); Assert.Equal(3, source.AdditionalFormats[1].NumberFormat!.DecimalDigits);
    }

    /// <summary>混合格式拼成数字/公式外观，独立XLSX包仍保留整体文字，不误发布业务数值。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task MixedLiteralExcelDoesNotInferNumberOrFormula(bool formula)
    {
        TextObject source = new() { Width = 80, Height = 10, Text = "[A][B]", ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = formula ? "=2+" : "1" },
            AdditionalFormats = [new() { ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = formula ? "2" : "23" } }] };
        var component = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => true });
        var output = (await new ArtsReport.Export.Excel.XlsxReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 100, Height = 50, Bands = [new() { Components = [component] }] }] }, FormatOptions = new ArtsReport.Export.Excel.XlsxExportOptions { AllowFormulas = true } })).Content;
        XlsxSchemaValidationTests.AssertValid(output);
        using System.IO.Compression.ZipArchive zip = new(new MemoryStream(output)); using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var xml = XDocument.Load(sheet);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"; var cell = Assert.Single(xml.Descendants(ns + "c"));
        Assert.Equal("inlineStr", (string?)cell.Attribute("t")); Assert.Equal(formula ? "=2+2" : "123", cell.Element(ns + "is")!.Value); Assert.Null(cell.Element(ns + "f")); Assert.Null(cell.Element(ns + "v"));
    }

    private static IReportTemplateSerializer Serializer(TemplateFormat format) => format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));
    private static string Source(string type, string text, string formats) => "<Report><ReportPage Name=\"P\"><DataBand Name=\"D\" Height=\"37.8\">" +
        (type == "TableCell" ? $"<TableObject Name=\"T\" Width=\"600\" Height=\"37.8\"><TableColumn Width=\"600\"/><TableRow Height=\"37.8\"><TableCell Name=\"C\" Text=\"{text}\">{formats}</TableCell></TableRow></TableObject>" : $"<{type} Name=\"V\" Width=\"600\" Height=\"37.8\" Text=\"{text}\">{formats}</{type}>") + "</DataBand></ReportPage></Report>";
}
