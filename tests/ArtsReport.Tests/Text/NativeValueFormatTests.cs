using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Serialization;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Text;

/// <summary>原生日期/时间/自定义显示、实际值类型、模板往返及诊断门禁。</summary>
public sealed class NativeValueFormatTests
{
    /// <summary>三入口×三类型×三模板格式组合，不通过删除旧拒绝门禁假装支持。</summary>
    public static IEnumerable<object[]> RoundTripCases()
    {
        foreach (string type in new[] { "TextObject", "CellularTextObject", "TableCell" })
            foreach (ReportValueFormatKind kind in new[] { ReportValueFormatKind.Date, ReportValueFormatKind.Time, ReportValueFormatKind.Custom })
                foreach (TemplateFormat format in new[] { TemplateFormat.Json, TemplateFormat.Xml, TemplateFormat.Frx })
                    yield return [type, kind, format];
    }

    /// <summary>原生显示格式与Excel独立保存，实际表达式仅求值一次，普通及分格文本/表格统一执行。</summary>
    [Theory, MemberData(nameof(RoundTripCases))]
    public async Task NativeFormatRoundTripsAndFormatsOnce(string type, ReportValueFormatKind kind, TemplateFormat template)
    {
        string display = kind switch { ReportValueFormatKind.Date => "yyyy-MM-dd", ReportValueFormatKind.Time => "HH:mm:ss", _ => "0.000" };
        using var input = Input(Source(type, $"Format=\"{kind}\" Format.Format=\"{display}\" ArtsReport.ExcelFormat=\"0.0000\""));
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options); Assert.Empty(options.Diagnostics);
        IReportTemplateSerializer serializer = template switch { TemplateFormat.Json => new JsonReportTemplateSerializer(), TemplateFormat.Xml => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream saved = new(); await serializer.WriteAsync(report, saved, new()); saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        var source = Assert.Single(report.Pages[0].Bands[0].Components);
        var cell = source is TableObject table ? table.Rows[0].Cells[0] : null;
        var model = cell?.ValueFormat ?? Assert.IsAssignableFrom<TextObject>(source).ValueFormat;
        Assert.NotNull(model); Assert.Equal(kind, model.Kind); Assert.Equal(display, model.Format);
        Assert.Equal("0.0000", cell?.FormatString ?? ((TextObject)source).FormatString);
        object value = kind == ReportValueFormatKind.Custom ? 0.125m : new DateTime(2024, 5, 20, 13, 14, 15);
        int calls = 0;
        var layout = new ReportComponentLayoutFactory().Create(source, 0, new() { EvaluateExpression = (_, _) => { calls++; return value; } });
        string actual = layout.Content is TextLayoutContent text ? text.Text : Assert.IsType<TableLayoutContent>(layout.Content).Rows[0].Cells[0].Text;
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, "{0:" + display + "}", value), actual); Assert.Equal(1, calls);
        if (type == "CellularTextObject") Assert.NotEmpty(Assert.IsType<TextLayoutContent>(layout.Content).Cells);
        if (kind == ReportValueFormatKind.Custom)
            Assert.Equal(0.125, layout.Content is TextLayoutContent numeric ? numeric.NumericValue : ((TableLayoutContent)layout.Content).Rows[0].Cells[0].NumericValue);
    }

    /// <summary>三个原生类型缺省字符串分别恢复d/t/G，不能误读为Excel格式码。</summary>
    [Theory]
    [InlineData("Date", "d")] [InlineData("Time", "t")] [InlineData("Custom", "G")]
    public async Task NativeDefaultsRemainDistinct(string kind, string expected)
    {
        using var input = Input(Source("TextObject", $"Format=\"{kind}\""));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var text = Assert.IsType<TextObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.Equal(expected, text.ValueFormat!.Format); Assert.Null(text.NumberFormat); Assert.Null(text.FormatString);
    }

    /// <summary>区域显示由实际运行区域决定，不修改线程区域或把日期字符串强转为日期。</summary>
    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("zh-CN")] [InlineData("fr-FR")]
    public void LocaleAndActualValueTypeMatchDotNet(string culture)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            TextObject text = new() { Expression = "[V]", ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "d" } };
            DateTime date = new(2024, 5, 20, 13, 14, 15);
            var factory = new ReportComponentLayoutFactory();
            Assert.Equal(date.ToString("d", CultureInfo.CurrentCulture), Assert.IsType<TextLayoutContent>(factory.Create(text, 0, new() { EvaluateExpression = (_, _) => date }).Content).Text);
            Assert.Equal("date-string", Assert.IsType<TextLayoutContent>(factory.Create(text, 0, new() { EvaluateExpression = (_, _) => "date-string" }).Content).Text);
            Assert.Equal(culture, CultureInfo.CurrentCulture.Name);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>混合文本逐值格式化且保留前后缀，表格委托同一个解析入口。</summary>
    [Theory]
    [InlineData("TextObject")] [InlineData("CellularTextObject")] [InlineData("TableCell")]
    public async Task MixedTextUsesSharedFormatting(string type)
    {
        string xml = Source(type, "Format=\"Date\" Format.Format=\"yyyy-MM-dd\"").Replace("[Rows.V]", "D:[Rows.V]/[Rows.Empty]", StringComparison.Ordinal);
        using var input = Input(xml); var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        int calls = 0;
        var layout = new ReportComponentLayoutFactory().Create(report.Pages[0].Bands[0].Components[0], 0, new() { EvaluateExpression = (expression, _) => { calls++; return expression.Contains("Empty", StringComparison.Ordinal) ? null : new DateTime(2024, 5, 20); } });
        Assert.Equal("D:2024-05-20/", layout.Content is TextLayoutContent text ? text.Text : Assert.IsType<TableLayoutContent>(layout.Content).Rows[0].Cells[0].Text);
        Assert.Equal(2, calls);
    }

    /// <summary>未支持的原生附加属性仍严格拒绝，新增类型不是撤除整个诊断入口。</summary>
    [Theory]
    [InlineData("Date")] [InlineData("Time")] [InlineData("Custom")]
    public async Task UnknownPropertiesRemainRejected(string kind)
    {
        using var input = Input(Source("TextObject", $"Format=\"{kind}\" Format.Future=\"x\""));
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, options));
        Assert.Equal("FRX_TEXT_FORMAT_UNSUPPORTED", Assert.Single(options.Diagnostics).Code);
    }

    /// <summary>配置互斥和非法实际日期格式在求值前/求值后各自明确失败，静态检查不猜值类型。</summary>
    [Fact]
    public async Task InvalidConfigurationAndActualFormatAreExplicit()
    {
        TextObject text = new() { Expression = "[V]", Width = 20, Height = 5, ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "Q" }, NumberFormat = new() };
        int calls = 0; var options = new ReportLayoutOptions { EvaluateExpression = (_, _) => { calls++; return new DateTime(2024, 5, 20); } };
        Assert.Throws<ReportLayoutException>(() => new ReportComponentLayoutFactory().Create(text, 0, options)); Assert.Equal(0, calls);
        var report = new ReportDocument { Pages = [new() { Bands = [new() { Height = 10, Components = [text] }] }] };
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TEXT_VALUE_FORMAT_INVALID");
        using MemoryStream saved = new(); await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report, saved, new()));
        text.NumberFormat = null;
        Assert.Throws<ReportLayoutException>(() => new ReportComponentLayoutFactory().Create(text, 0, options)); Assert.Equal(1, calls);
    }

    /// <summary>原生TimeSpan按可解析时间分支执行，非可解析值保持其.NET格式化，不自行丢弃天数。</summary>
    [Fact]
    public void TimeSpanFollowsNativeCustomContract()
    {
        var span = new TimeSpan(13, 14, 15);
        TextObject text = new() { Expression = "[V]", ValueFormat = new() { Kind = ReportValueFormatKind.Time, Format = "HH:mm:ss" } };
        Assert.True(DateTime.TryParse(span.ToString(), CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime time));
        var content = Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(text, 0, new() { EvaluateExpression = (_, _) => span }).Content);
        Assert.Equal(time.ToString("HH:mm:ss", CultureInfo.CurrentCulture), content.Text);
        text.ValueFormat.Format = "c";
        var longSpan = TimeSpan.FromDays(2);
        Assert.False(DateTime.TryParse(longSpan.ToString(), CultureInfo.CurrentCulture, DateTimeStyles.None, out _));
        Assert.Equal(longSpan.ToString("c"), Assert.IsType<TextLayoutContent>(new ReportComponentLayoutFactory().Create(text, 0, new() { EvaluateExpression = (_, _) => longSpan }).Content).Text);
    }

    /// <summary>选择数字显示显式切换策略，撤销仍完整恢复原日期配置与Excel码。</summary>
    [Fact]
    public async Task NumberSwitchRestoresOriginalValueFormatOnUndo()
    {
        DesignerState state = new(); state.AddText(); var text = Assert.IsType<TextObject>(state.SelectedComponent);
        text.ValueFormat = new() { Kind = ReportValueFormatKind.Date, Format = "yyyy-MM-dd" }; text.FormatString = "yyyy-mm-dd";
        state.SetTextNumberFormat(text, new() { DecimalDigits = 2 }); Assert.Null(text.ValueFormat);
        await state.UndoAsync(); var restored = Assert.IsType<TextObject>(state.SelectedComponent);
        Assert.Equal("yyyy-MM-dd", restored.ValueFormat!.Format); Assert.Null(restored.NumberFormat); Assert.Equal("yyyy-mm-dd", restored.FormatString);
    }

    private static MemoryStream Input(string source) => new(Encoding.UTF8.GetBytes(source));
    private static string Source(string type, string properties)
    {
        string item = type == "TableCell" ? $"<TableObject Name=\"Table\" Width=\"151.2\" Height=\"37.8\"><TableColumn Width=\"151.2\"/><TableRow Height=\"37.8\"><TableCell Name=\"Value\" Text=\"[Rows.V]\" {properties}/></TableRow></TableObject>"
            : $"<{type} Name=\"Value\" Width=\"302.4\" Height=\"37.8\" Text=\"[Rows.V]\" {properties}/>";
        return $"<Report><ReportPage Name=\"Page1\"><DataBand Name=\"Rows\" Height=\"37.8\" DataSource=\"Rows\">{item}</DataBand></ReportPage></Report>";
    }
}
