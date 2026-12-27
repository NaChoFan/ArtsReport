using ArtsReport.Tests.Designer;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>显式架构只传元数据；验证原子增补、来源隔离、空数据和实际设计/渲染链路。</summary>
public sealed class ReportDataSchemaTests
{
    private static Task<Report> EmptyAsync() => Report.FromStringAsync("{\"pages\":[{\"bands\":[{\"kind\":\"Data\",\"height\":30,\"dataSourceName\":\"Rows\",\"components\":[{\"$type\":\"text\",\"width\":60,\"height\":10,\"expression\":\"[Fields.Amount]\"}]}]}]}");

    /// <summary>空JSON仍把Decimal字段送到实际设计草稿，注册正文不写进模板。</summary>
    [Fact]
    public async Task EmptyJsonHasExplicitTypedDesignerFields()
    {
        using Report report = await EmptyAsync();
        var source = report.RegisterDataSchema("Rows", [new() { Name = "Amount", DataType = "Decimal", DisplayName = "金额" }]);
        Assert.False(source.Enabled);
        source.Enabled = true;
        report.RegisterJsonData(source.Name, "[]");
        DesignerState state = await DesignerRegisteredSchemaTests.OpenActualDraftAsync(report);
        Assert.Contains(DesignerExpressionCatalog.Build(state.Report, "Rows"), item => item.Snippet == "[Rows.Amount]" && item.Description.Contains("Decimal"));
        Assert.Empty((await report.PrepareAsync()).Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components));
    }

    /// <summary>显式投影不被枚举来猜架构，直到正式渲染才读取；金额类型保留。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectionIsDeferredWhileSchemaReachesDesigner(bool empty)
    {
        using Report report = await EmptyAsync();
        var source = report.RegisterDataSchema("Rows", [new() { Name = "Amount", DataType = "Decimal" }]);
        source.Enabled = true;
        int reads = 0;
        decimal[] amounts = empty ? [] : [37.25m];
        report.RegisterData(source.Name, amounts, amount => { reads++; return new Dictionary<string, object?> { ["Amount"] = amount }; });
        var state = await DesignerRegisteredSchemaTests.OpenActualDraftAsync(report);
        Assert.Contains(DesignerExpressionCatalog.Build(state.Report, "Rows"), item => item.Snippet == "[Rows.Amount]");
        Assert.Equal(0, reads);
        string html = System.Text.Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Equal(empty ? 0 : 1, reads);
        if (empty) Assert.DoesNotContain("37.25", html);
        else Assert.Contains("37.25", html);
    }

    /// <summary>既有模板字段与SQL定义/启用状态保留，已注册JSON覆盖继续生效，架构不会退役绑定。</summary>
    [Fact]
    public async Task ExistingDefinitionsAndDataBindingRemainAuthoritative()
    {
        using Report report = await EmptyAsync();
        var source = report.RegisterDataSchema("Rows", [new() { Name = "Amount", DataType = "Decimal", Alias = "原金额" }]);
        source.Kind = ReportDataSourceKind.Sql;
        source.Source = "不得连接";
        source.Query = "不得运行";
        source.Enabled = true;
        report.RegisterJsonData("Rows", "[{\"Amount\":19.75}]");
        Assert.Same(source, report.RegisterDataSchema("rows", [new() { Name = "amount", DataType = "String" }, new() { Name = "Name" }]));
        Assert.Equal("Decimal", source.Fields[0].DataType);
        Assert.Equal("原金额", source.Fields[0].Alias);
        Assert.Equal("不得运行", source.Query);
        Assert.Equal(ReportDataSourceKind.Sql, source.Kind);
        Assert.True(source.Enabled);
        Assert.Contains("19.75", System.Text.Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content));
    }

    /// <summary>所有字段元数据均复制，调用方修改对象或清空原列表不影响模板。</summary>
    [Fact]
    public async Task CopiesMetadataAndPreservesDisabledFields()
    {
        using Report report = await EmptyAsync();
        ReportDataField field = new() { Name = "City", Path = "Address.City", DataType = "String", Alias = "别名", DisplayName = "城市", ReferenceName = "域.City", Enabled = false, Expression = "\"示例\"" };
        List<ReportDataField> fields = [field];
        var copy = Assert.Single(report.RegisterDataSchema("Rows", fields).Fields);
        Assert.NotSame(field, copy);
        field.Name = "Changed";
        fields.Clear();
        Assert.Equal(("City", "Address.City", "String", "别名", "城市", "域.City", false, "\"示例\""),
            (copy.Name, copy.Path, copy.DataType, copy.Alias, copy.DisplayName, copy.ReferenceName, copy.Enabled, copy.Expression));
    }

    /// <summary>末项元数据错误时不允许新源或前面的字段部分落入模板。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidLateFieldDoesNotPartiallyCommit(bool existing)
    {
        using Report report = await EmptyAsync();
        if (existing) report.RegisterDataSchema("Rows", [new() { Name = "Original" }]);
        string before = await report.SaveContentAsync("report.json");
        Assert.Throws<ArgumentException>(() => report.RegisterDataSchema("Rows", [new() { Name = "First" }, new() { Name = " " }]));
        Assert.Equal(before, await report.SaveContentAsync("report.json"));
    }

    /// <summary>调用方元数据枚举器失败也不产生部分架构。</summary>
    [Fact]
    public async Task MetadataIteratorFailureIsAtomic()
    {
        using Report report = await EmptyAsync();
        static IEnumerable<ReportDataField> BadFields() { yield return new() { Name = "First" }; throw new InvalidOperationException("合成元数据失败"); }
        Assert.Throws<InvalidOperationException>(() => report.RegisterDataSchema("Rows", BadFields()));
        Assert.Empty(report.Document.DataSources);
    }

    /// <summary>重复短名、别名冲突及未加载/释放状态必须明确拒绝。</summary>
    [Fact]
    public async Task RejectsAmbiguousNamesAndInvalidLifecycle()
    {
        using Report empty = new();
        Assert.Throws<InvalidOperationException>(() => empty.RegisterDataSchema("Rows", []));
        using Report report = await EmptyAsync();
        Assert.Throws<ArgumentException>(() => report.RegisterDataSchema("Rows", [new() { Name = "A" }, new() { Name = "a" }]));
        report.Document.DataSources.Add(new() { Name = "Other", Alias = "Rows" });
        Assert.Throws<ArgumentException>(() => report.RegisterDataSchema("Rows", []));
        Assert.Single(report.Document.DataSources);
        report.Dispose();
        Assert.Throws<ObjectDisposedException>(() => report.RegisterDataSchema("Rows", []));
    }
}
