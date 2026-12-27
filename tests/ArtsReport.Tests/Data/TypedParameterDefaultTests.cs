using System.Globalization;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Data;

/// <summary>默认参数按模板声明类型解析，不泄露非法默认值，不把数值当文本拼接。</summary>
public sealed class TypedParameterDefaultTests
{
    /// <summary>明确装箱为声明类型，含CLR别名和可空后缀，避免switch共同数值类型损失精度。</summary>
    [Theory]
    [InlineData("Byte", "255", typeof(byte))][InlineData("SByte", "-128", typeof(sbyte))]
    [InlineData("short", "-32768", typeof(short))][InlineData("UInt16", "65535", typeof(ushort))]
    [InlineData("System.Int32?", "4", typeof(int))][InlineData("UInt32", "4294967295", typeof(uint))]
    [InlineData("Int64", "9007199254740993", typeof(long))][InlineData("UInt64", "18446744073709551615", typeof(ulong))]
    [InlineData("Decimal", "123456789.123456789", typeof(decimal))]
    [InlineData("Single", "1.25", typeof(float))][InlineData("Double", "1e20", typeof(double))]
    [InlineData("Boolean", "true", typeof(bool))]
    [InlineData("DateTime", "2026-11-04T01:02:03Z", typeof(DateTime))]
    [InlineData("DateTimeOffset", "2026-11-04T09:02:03+08:00", typeof(DateTimeOffset))]
    [InlineData("DateOnly", "2026-11-04", typeof(DateOnly))][InlineData("TimeOnly", "09:02:03", typeof(TimeOnly))]
    [InlineData("TimeSpan", "01:02:03", typeof(TimeSpan))]
    [InlineData("Guid", "00000000-0000-0000-0000-000000000004", typeof(Guid))]
    public void DeclaredScalarTypeAndExactValueArePreserved(string type, string text, Type expected)
    {
        object? value = ReportParameterBag.FromDefinitions(Report(type, text).Parameters).Get("P");
        Assert.NotNull(value); Assert.Equal(expected, value.GetType());
        if (value is long integer) Assert.Equal(9007199254740993L, integer);
        if (value is ulong unsigned) Assert.Equal(ulong.MaxValue, unsigned);
        if (value is decimal amount) Assert.Equal(123456789.123456789m, amount);
    }

    /// <summary>非法值明确失败，错误不含值或底层解析异常正文。</summary>
    [Theory]
    [InlineData("Int32", "SYNTHETIC_SECRET")][InlineData("Int32", "")][InlineData("Int32", "1.5")]
    [InlineData("Byte", "256")][InlineData("Double", "NaN")][InlineData("Double", "1e400")]
    [InlineData("Boolean", "1")][InlineData("DateOnly", "11/04/2026")]
    [InlineData("DateTimeOffset", "2026-11-04T09:02:03")][InlineData("Custom.Type", "SYNTHETIC_SECRET")]
    public void InvalidDefaultFailsWithoutEcho(string type, string text)
    {
        var exception = Assert.Throws<FormatException>(() => ReportParameterBag.FromDefinitions(Report(type, text).Parameters));
        Assert.Contains("默认值", exception.Message); Assert.Null(exception.InnerException);
        Assert.DoesNotContain("SYNTHETIC_SECRET", exception.ToString());
    }

    /// <summary>null仍为空，字符串/Object原文及空白精确保留；不把空文本擅自当null。</summary>
    [Theory]
    [InlineData("String")][InlineData("System.String")][InlineData("Object")]
    public void TextAndNullRemainDistinct(string type)
    {
        foreach (string? text in new string?[] { null, "", " 4 ", "null" })
            Assert.Equal(text, ReportParameterBag.FromDefinitions(Report(type, text).Parameters).Get("P"));
        Assert.Null(ReportParameterBag.FromDefinitions(Report("Int32", null).Parameters).Get("P"));
    }

    /// <summary>小数解析不依赖当前系统区域，默认数值与显式宿主覆盖是不同层。</summary>
    [Fact]
    public void InvariantDefaultAndExplicitOverride()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var bag = ReportParameterBag.FromDefinitions(Report("Decimal", "1.25").Parameters);
            Assert.Equal(1.25m, bag.Get("P")); bag.Set("P", 9); Assert.Equal(9, bag.Get("P"));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    /// <summary>普通和Matrix试算使用同一个类型化默认袋，非法默认值不使组件崩溃。</summary>
    [Fact]
    public async Task OrdinaryAndMatrixUseTypedDefaultsAndRejectInvalid()
    {
        var report = Report("Int32", "4");
        var ordinary = await DesignerExpressionSample.EvaluateAsync(report, null, "3 + [Parameters.P]", "{}");
        Assert.True(ordinary.Succeeded, ordinary.Error); Assert.Equal("7", ordinary.DisplayValue);
        var matrix = await DesignerExpressionSample.EvaluateMatrixConditionAsync(report, "Matrix1", "Value + [Parameters.P] > 10", """{"AggregateValue":7,"RowIndex":0,"ColumnIndex":0}""");
        Assert.True(matrix.Succeeded, matrix.Error); Assert.Equal("True", matrix.DisplayValue, ignoreCase: true);
        report.Parameters[0].DefaultValue = "SYNTHETIC_SECRET";
        var invalid = await DesignerExpressionSample.EvaluateAsync(report, null, "[Parameters.P]", "{}");
        Assert.False(invalid.Succeeded); Assert.Contains("默认值", invalid.Error); Assert.DoesNotContain("SYNTHETIC_SECRET", invalid.Error);
        var invalidMatrix = await DesignerExpressionSample.EvaluateMatrixConditionAsync(report, "Matrix1", "Value > [Parameters.P]", """{"AggregateValue":7,"RowIndex":0,"ColumnIndex":0}""");
        Assert.False(invalidMatrix.Succeeded); Assert.Contains("默认值", invalidMatrix.Error);
    }

    /// <summary>完整预览使用相同默认类型；显式覆盖不改模板，非法默认值在取数前失败而不被覆盖掩盖。</summary>
    [Fact]
    public async Task FullPreviewAndExplicitOverrideShareDefaultPolicy()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); state.Report.Parameters = Report("Int32", "4").Parameters;
        var page = state.Report.Pages[0]; page.Bands.Clear();
        page.Bands.Add(new() { Kind = ReportBandKind.PageHeader, Height = 20, Components = [new TextObject { Name = "Result", Expression = "3 + [Parameters.P]", Width = 60, Height = 8 }] });
        string before = await state.CaptureSavePointAsync();
        static string Body(string html) => System.Net.WebUtility.HtmlDecode(Assert.Single(System.Text.RegularExpressions.Regex.Matches(html,
            "<div class=\"report-text-lines\"[^>]*>(?<value>[^<]*)</div>").Cast<System.Text.RegularExpressions.Match>()).Groups["value"].Value);
        Assert.Equal("7", Body(await state.PreviewHtmlAsync())); Assert.Null(state.ErrorMessage);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"parameters":{"P":8},"dataSources":{}}"""));
        Assert.Equal("11", Body(await state.PreviewHtmlAsync())); Assert.Equal("4", state.Report.Parameters[0].DefaultValue);
        Assert.Equal(before, await state.CaptureSavePointAsync());
        state.Report.Parameters[0].DefaultValue = "SYNTHETIC_SECRET";
        Assert.Empty(await state.PreviewHtmlAsync()); Assert.Contains("默认值", state.ErrorMessage);
        Assert.DoesNotContain("SYNTHETIC_SECRET", state.ErrorMessage);
    }

    /// <summary>父子完整路径仍独立且忽略大小写；类型化不把运行值写回定义或折叠同名叶。</summary>
    [Fact]
    public void NestedDefinitionsRetainIdentityAndText()
    {
        ReportParameter parent = new() { Name = "Group", DefaultValue = "父值", Parameters = [new() { Name = "P", DataType = "Int32", DefaultValue = "4" }] };
        var bag = ReportParameterBag.FromDefinitions([parent, new() { Name = "P", DataType = "Decimal", DefaultValue = "1.25" }]);
        Assert.Equal("父值", bag.Get("Group")); Assert.Equal(4, Assert.IsType<int>(bag.Get("group.p")));
        Assert.Equal(1.25m, Assert.IsType<decimal>(bag.Get("P"))); Assert.Equal("4", parent.Parameters[0].DefaultValue);
    }

    /// <summary>未引用的非法默认值也不能被显式覆盖隐藏；DataService在解析任何SQL之前转成既有数据错误。</summary>
    [Fact]
    public async Task InvalidUnusedDefaultFailsBeforeAnySourceAndOverride()
    {
        var report = Report("Int32", "SYNTHETIC_SECRET");
        report.DataSources.Add(new() { Name = "NeverAccess", Kind = ReportDataSourceKind.Sql, Query = "NEVER_EXECUTE" });
        ReportDataResolveOptions options = new(); options.Parameters.Set("P", 8);
        var error = await Assert.ThrowsAsync<ReportDataSourceException>(() => new ReportDataService().ResolveAsync(report, options));
        Assert.Contains("默认值", error.Message); Assert.DoesNotContain("SYNTHETIC_SECRET", error.ToString());
        Assert.Equal(8, options.Parameters.Get("P"));
        var sample = await DesignerExpressionSample.EvaluateAsync(report, null, "3 + 4", "{}");
        Assert.False(sample.Succeeded); Assert.Contains("默认值", sample.Error);
    }

    private static ReportDocument Report(string type, string? text) => new() { Parameters = [new() { Name = "P", DataType = type, DefaultValue = text }] };
}
