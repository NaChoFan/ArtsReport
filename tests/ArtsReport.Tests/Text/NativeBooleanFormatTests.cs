using ArtsReport.Tests.Export.Excel;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Export.Excel;
using ArtsReport.Designer.WebAssembly.Components;
using ArtsReport.Designer.WebAssembly.State;
using Microsoft.AspNetCore.Components;

namespace ArtsReport.Tests.Text;

/// <summary>Boolean原生真实类型语义、三格式往返、文字导出安全与设计器事务回归。</summary>
public sealed class NativeBooleanFormatTests
{
    /// <summary>三个入口、三种模板及真假分支；分格文字也不能误判业务数值。</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (string type in new[] { "TextObject", "CellularTextObject", "TableCell" })
            foreach (TemplateFormat format in new[] { TemplateFormat.Json, TemplateFormat.Xml, TemplateFormat.Frx })
                foreach (bool value in new[] { false, true }) yield return [type, format, value];
    }

    /// <summary>独立原生真假文字保存重开，Excel格式不占用原生Format.Format，表达式仅求值一次。</summary>
    [Theory, MemberData(nameof(Cases))]
    public async Task ThreeFormatsKeepNativeBooleanAndLiteralOutput(string type, TemplateFormat format, bool value)
    {
        using var input = Input(Source(type, "Format=\"Boolean\" Format.TrueText=\"=2+2\" Format.FalseText=\"123\" ArtsReport.ExcelFormat=\"0.000\""));
        var load = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, load); Assert.Empty(load.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new());
        if (format == TemplateFormat.Frx)
        {
            saved.Position = 0; var xml = XDocument.Load(saved); var node = Assert.Single(xml.Descendants(type));
            Assert.Equal("Boolean", (string?)node.Attribute("Format")); Assert.Null(node.Attribute("Format.Format"));
            Assert.Equal("0.000", (string?)node.Attribute("ArtsReport.ExcelFormat"));
        }
        saved.Position = 0; report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var source = report.Pages[0].Bands[0].Components[0]; var configuration = Value(source);
        Assert.Equal(ReportValueFormatKind.Boolean, configuration.Kind); Assert.Equal("=2+2", configuration.TrueText); Assert.Equal("123", configuration.FalseText);
        int calls = 0; var component = Create(source, value, () => calls++);
        Assert.Equal(1, calls); Assert.Equal(value ? "=2+2" : "123", Text(component));
        byte[] output = (await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = new() { Pages = [new() { Width = 100, Height = 50, Bands = [new() { Components = [component] }] }] }, FormatOptions = new XlsxExportOptions { AllowFormulas = true } })).Content;
        XlsxSchemaValidationTests.AssertValid(output); using ZipArchive zip = new(new MemoryStream(output)); using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"; var workbook = XDocument.Load(sheet);
        Assert.Empty(workbook.Descendants(ns + "v")); Assert.Empty(workbook.Descendants(ns + "f"));
        Assert.All(workbook.Descendants(ns + "c"), cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
        Assert.Equal(value ? "=2+2" : "123", string.Concat(workbook.Descendants(ns + "t").Select(item => item.Value)));
    }

    /// <summary>不把字符串、数值、日期和时长强转bool；空值仍由既有NullValue文本规则处理。</summary>
    [Theory]
    [InlineData("true")] [InlineData("false")] [InlineData("string")] [InlineData("number")] [InlineData("date")] [InlineData("duration")] [InlineData("null")] [InlineData("dbnull")]
    public void OnlyActualBoolUsesMapping(string feature)
    {
        object? value = feature switch { "true" => true, "false" => false, "number" => 1, "date" => new DateTime(2024, 5, 20), "duration" => TimeSpan.FromDays(2), "null" => null, "dbnull" => DBNull.Value, _ => "true" };
        TextObject source = new() { Width = 80, Height = 10, Expression = "[V]", NullValue = "空", ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = "否" } };
        var result = Assert.IsType<TextLayoutContent>(Create(source, value).Content);
        Assert.Equal(value is bool actual ? (actual ? "是" : "否") : value is null or DBNull ? "空" : value.ToString(), result.Text);
        Assert.True(result.PreserveText); Assert.Null(result.NumericValue); Assert.Null(result.DateTimeValue); Assert.Null(result.TimeSpanValue);
    }

    /// <summary>缺省真/假文字恢复True/False；明确空串/空白不会被默认值替换。</summary>
    [Theory]
    [InlineData("", "True", "False")] [InlineData("Format.TrueText=\"\" Format.FalseText=\" \"", "", " ")]
    public async Task DefaultsAndExplicitEmptyAreDistinct(string properties, string yes, string no)
    {
        using var input = Input(Source("TextObject", "Format=\"Boolean\" " + properties));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); var source = report.Pages[0].Bands[0].Components[0];
        Assert.Equal(yes, Value(source).TrueText); Assert.Equal(no, Value(source).FalseText);
        Assert.Equal(yes, Text(Create(source, true))); Assert.Equal(no, Text(Create(source, false)));
    }

    /// <summary>隐藏比较的是原值而不是自定义文字；混合文本逐占位映射，关闭表达式不求值。</summary>
    [Fact]
    public void MixedHiddenAndDisabledKeepTextContract()
    {
        TextObject source = new() { Width = 80, Height = 10, Text = "A:[V]/[V]", ValueFormat = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = "否" } };
        int calls = 0; Assert.Equal("A:是/是", Text(Create(source, true, () => calls++))); Assert.Equal(2, calls);
        source.Expression = "[V]"; source.HideValue = "True"; Assert.Empty(Text(Create(source, true)));
        source.HideValue = "是"; Assert.Equal("是", Text(Create(source, true)));
        source.AllowExpressions = false; calls = 0; Assert.Equal("[V]", Text(Create(source, true, () => calls++))); Assert.Equal(0, calls);
    }

    /// <summary>未知Boolean属性不能只因类型已支持就撤除严格诊断；宽松仍给位置及入口错误码。</summary>
    [Theory]
    [InlineData("TextObject", "Format.Format=\"G\"")] [InlineData("TableCell", "Format.Format=\"G\"")]
    [InlineData("TextObject", "Format.Plugin=\"x\"")] [InlineData("TableCell", "Format.TrueTex=\"yes\"")]
    public async Task UnsupportedPropertiesRemainDiagnosed(string type, string extra)
    {
        string xml = Source(type, "Format=\"Boolean\" " + extra);
        using var strict = Input(xml); await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(strict, new() { RejectUnsupportedContent = true }));
        using var loose = Input(xml); ReportLoadOptions options = new(); await new FrxReportTemplateSerializer().ReadAsync(loose, options);
        Assert.Contains(options.Diagnostics, item => item.Code == (type == "TableCell" ? "FRX_TABLE_FORMAT_UNSUPPORTED" : "FRX_TEXT_FORMAT_UNSUPPORTED"));
    }

    /// <summary>真假文字修改发送独立副本，保留空白和另一分支，批量格及撤销维护配置。</summary>
    [Theory]
    [InlineData(true, "")] [InlineData(false, " ")] [InlineData(true, "=2+2")]
    public async Task EditorCopyAndBatchUndoKeepBooleanBranches(bool branch, string text)
    {
        ReportValueFormat original = new() { Kind = ReportValueFormatKind.Boolean, TrueText = "是", FalseText = "否" }; ReportValueFormat? changed = null;
        var editor = new ReportValueFormatEditor(); typeof(ReportValueFormatEditor).GetProperty("Value")!.SetValue(editor, original);
        typeof(ReportValueFormatEditor).GetProperty("ValueChanged")!.SetValue(editor, EventCallback.Factory.Create<ReportValueFormat?>(new object(), (ReportValueFormat? value) => changed = value));
        await (Task)typeof(ReportValueFormatEditor).GetMethod("ChangeBooleanTextAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, [branch, new ChangeEventArgs { Value = text }])!;
        Assert.NotSame(original, changed); Assert.Equal("是", original.TrueText); Assert.Equal("否", original.FalseText);
        Assert.Equal(branch ? text : "是", changed!.TrueText); Assert.Equal(branch ? "否" : text, changed.FalseText);
        DesignerState state = new(); state.AddTable(); var table = Assert.IsType<TableObject>(state.SelectedComponent);
        state.SelectTableCell(table, table.Rows[0].Cells[0]); state.SelectTableCell(table, table.Rows[0].Cells[1], true); state.SetSelectedTableCellValueFormat(changed);
        Assert.NotSame(table.Rows[0].Cells[0].ValueFormat, table.Rows[0].Cells[1].ValueFormat); Assert.Equal(changed.TrueText, table.Rows[0].Cells[0].ValueFormat!.TrueText);
        await state.UndoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Null(table.Rows[0].Cells[0].ValueFormat);
        await state.RedoAsync(); table = Assert.IsType<TableObject>(state.SelectedComponent); Assert.Equal(changed.FalseText, table.Rows[0].Cells[1].ValueFormat!.FalseText);
    }

    /// <summary>空引用配置在求值/事务前拒绝，布尔与数值显示互斥。</summary>
    [Fact]
    public void InvalidConfigurationFailsBeforeEvaluation()
    {
        var invalid = new ReportValueFormat { Kind = ReportValueFormatKind.Boolean, TrueText = null! };
        Assert.NotNull(invalid.GetValidationError()); int calls = 0;
        Assert.Throws<ReportLayoutException>(() => Create(new TextObject { Expression = "[V]", ValueFormat = invalid }, true, () => calls++)); Assert.Equal(0, calls);
        Assert.NotNull(new ReportValueFormat { Kind = ReportValueFormatKind.Boolean }.GetValidationError(new()));
    }

    /// <summary>原生Matrix正文角色真假字段通过严格外观入口及三格式保存，数值聚合不能被强转true。</summary>
    [Theory]
    [InlineData(TemplateFormat.Json)] [InlineData(TemplateFormat.Xml)] [InlineData(TemplateFormat.Frx)]
    public async Task NativeMatrixRoleKeepsBooleanFormatWithoutChangingNumericAggregate(TemplateFormat format)
    {
        var xml = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-matrix-percent-format.frx"));
        var cell = xml.Descendants("TableCell").Single(item => item.Attribute("Format") is not null);
        cell.Attributes().Where(item => item.Name.LocalName.StartsWith("Format.", StringComparison.Ordinal)).Remove();
        cell.SetAttributeValue("Format", "Boolean"); cell.SetAttributeValue("Format.TrueText", "是"); cell.SetAttributeValue("Format.FalseText", "否");
        using var input = Input(xml.ToString()); var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = format switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true }); var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal("是", matrix.Appearance!.Detail.Detail.ValueFormat!.TrueText); Assert.Equal("否", matrix.Appearance.Detail.Detail.ValueFormat.FalseText);
        ReportExecutionContext context = new(); context.SetTable(new("Rows", [new(new Dictionary<string, object?> { ["R"] = "A", ["C"] = "X", ["V"] = 1m })]));
        var evaluator = new ArtsReport.Scripting.BasicReportExpressionEvaluator();
        var result = new ReportComponentLayoutFactory().Create(matrix, 0, new() { ExecutionContext = context, EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }) });
        var table = Assert.IsType<TableLayoutContent>(result.Content); Assert.Equal("1", table.Rows[1].Cells[1].Text);
        Assert.Equal(1d, table.Rows[1].Cells[1].MatrixAggregateValue); Assert.True(table.Rows[1].Cells[1].PreserveText); Assert.Null(table.Rows[1].Cells[1].NumericValue);
    }

    private static ReportValueFormat Value(ReportComponent component) => component is TableObject table ? table.Rows[0].Cells[0].ValueFormat! : ((TextObject)component).ValueFormat!;
    private static LayoutComponent Create(ReportComponent source, object? value, Action? counted = null) => new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => { counted?.Invoke(); return value; } });
    private static string Text(LayoutComponent component) => component.Content is TextLayoutContent text ? text.Text : Assert.IsType<TableLayoutContent>(component.Content).Rows[0].Cells[0].Text;
    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));
    private static string Source(string type, string properties) => "<Report><ReportPage Name=\"P\"><DataBand Name=\"D\" Height=\"37.8\">" +
        (type == "TableCell" ? $"<TableObject Name=\"T\" Width=\"302.4\" Height=\"37.8\"><TableColumn Width=\"302.4\"/><TableRow Height=\"37.8\"><TableCell Name=\"C\" Text=\"[V]\" {properties}/></TableRow></TableObject>" : $"<{type} Name=\"Value\" Width=\"302.4\" Height=\"37.8\" Text=\"[V]\" {properties}/>") + "</DataBand></ReportPage></Report>";
}
