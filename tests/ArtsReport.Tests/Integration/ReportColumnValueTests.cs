using ArtsReport.Integration;
using ArtsReport.Scripting;

namespace ArtsReport.Tests.Integration;

/// <summary>限定数据列、精确类型/null、别名及父关系的真实脚本/布局回归，不读取外部服务或打印。</summary>
public sealed class ReportColumnValueTests
{
    private const string Template = """
        {"dataSources":[{"name":"Rows","kind":"Object","fields":[{"name":"Value"}]}],"pages":[{"bands":[{"kind":"Data","height":10,"dataSourceName":"Rows","components":[{"$type":"text","width":150,"height":10,"expression":"Read()"}]}]}]}
        """;

    /// <summary>已声明null按准确CLR类型转默认值，可空方法仍null；Nullable声明不强行转为零。</summary>
    [Theory]
    [InlineData("Int32", 0)]
    [InlineData("Boolean", false)]
    [InlineData("String", "")]
    [InlineData("Char", ' ')]
    [InlineData("Decimal?", null)]
    [InlineData("System.Nullable<System.Int32>", null)]
    [InlineData("UnknownBusinessType", null)]
    [InlineData("Byte[]", null)]
    public async Task NullConversionUsesDeclaredType(string type, object? expected)
    {
        using Report report = await CreateAsync(null, type);
        await report.PrepareAsync(); Assert.Equal(expected, report.GetParameterValue("Normal")); Assert.Null(report.GetParameterValue("Nullable"));
    }

    /// <summary>常见非基础结构类型的null默认明确，不通过动态反射装载任意业务类型。</summary>
    [Fact]
    public async Task KnownStructNullDefaultsPreserveTypes()
    {
        foreach ((string type, object expected) in new (string, object)[]
        {
            ("Decimal", 0m), ("DateTime", DateTime.MinValue), ("DateTimeOffset", DateTimeOffset.MinValue),
            ("DateOnly", DateOnly.MinValue), ("TimeOnly", TimeOnly.MinValue), ("TimeSpan", TimeSpan.Zero), ("Guid", Guid.Empty),
        })
        {
            using Report report = await CreateAsync(DBNull.Value, type); await report.PrepareAsync();
            Assert.Equal(expected, report.GetParameterValue("Normal")); Assert.Null(report.GetParameterValue("Nullable"));
        }
    }

    /// <summary>Decimal与原业务对象保持精度/身份，两种方法均按已声明可转换标量类型处理非null。</summary>
    [Fact]
    public async Task NonNullValuesKeepPrecisionIdentityAndDeclaredConversion()
    {
        const decimal amount = 12345678901234567890.12345678m;
        using Report money = await CreateAsync(amount, "System.Decimal"); await money.PrepareAsync();
        Assert.Equal(amount, money.GetParameterValue("Normal")); Assert.Equal(amount, money.GetParameterValue("Nullable"));
        object payload = new();
        using Report reference = await CreateAsync(payload, "My.Business.Payload"); await reference.PrepareAsync();
        Assert.Same(payload, reference.GetParameterValue("Normal")); Assert.Same(payload, reference.GetParameterValue("Nullable"));
        using Report number = await CreateAsync("123", "Int32"); await number.PrepareAsync();
        Assert.Equal(123, number.GetParameterValue("Normal")); Assert.Equal(123, number.GetParameterValue("Nullable"));
    }

    /// <summary>所有宿主列读取只在有当前行的运行期有效，不能从开始/结束或空闲误取上一单据的行。</summary>
    [Fact]
    public async Task ColumnScopeDoesNotExposeStaleRows()
    {
        using Report report = await CreateAsync(37.5m, "Decimal");
        Assert.Null(report.GetColumnValue("Rows.Value")); Assert.Null(report.GetColumnValueNullable("Rows.Value"));
        report.StartReport += (_, _) => Assert.Null(report.GetColumnValue("Rows.Value"));
        report.FinishReport += (_, _) => Assert.Null(report.GetColumnValue("Rows.Value"));
        await report.PrepareAsync(); Assert.Equal(37.5m, report.GetParameterValue("Normal"));
        Assert.Null(report.GetColumnValue("Rows.Value"));
        report.Dispose(); Assert.Throws<ObjectDisposedException>(() => report.GetColumnValue("Rows.Value"));
    }

    /// <summary>别名与原名共用字典定义，另一个没有活动行的源不能退回其第一行。</summary>
    [Fact]
    public async Task AliasesLiteralDotsAndInactiveSourcesAreResolvedSafely()
    {
        using Report report = await CreateAsync(37.5m, "Decimal");
        report.Document.DataSources[0].Alias = "显示.行";
        report.Document.DataSources[0].Fields[0].Alias = "金额.值";
        report.Document.DataSources.Add(new() { Name = "Other", Fields = [new() { Name = "Value", DataType = "Decimal" }] });
        report.RegisterJsonData("Other", """[{"Value":999}]""");
        report.Document.ScriptCode = "object Read() { Parameters.Set(\"Normal\", Report.GetColumnValue(\"显示.行.金额.值\")); Parameters.Set(\"Other\", Report.GetColumnValue(\"Other.Value\")); Parameters.Set(\"Missing\", Report.GetColumnValue(\"Rows.Missing\")); return 1; }";
        await report.PrepareAsync(); Assert.Equal(37.5m, report.GetParameterValue("Normal")); Assert.Null(report.GetParameterValue("Other")); Assert.Null(report.GetParameterValue("Missing"));
    }

    /// <summary>字段及源歧义明确失败，不从多个同名声明随意选一个并发布成功页面。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousDictionaryNamesFail(bool source)
    {
        using Report report = await CreateAsync(37.5m, "Decimal");
        if (source)
        {
            report.Document.DataSources[0].Alias = "Rows";
            report.Document.DataSources.Add(new() { Name = "Other", Alias = "Rows" }); report.RegisterJsonData("Other", "[]");
        }
        else report.Document.DataSources[0].Fields.Add(new() { Name = "Duplicate", Alias = "Value" });
        if (!source) report.Document.DataSources[0].Fields[0].Alias = "Value";
        await Assert.ThrowsAsync<ReportScriptException>(() => report.PrepareAsync()); Assert.False(report.IsPrepared);
    }

    /// <summary>限定路径沿已有父关系按当前子行取值，支持父别名/关系名、字段路径；不复制父表查询算法。</summary>
    [Fact]
    public async Task ParentRelationUsesMatchingRowAndNestedDeclaredPath()
    {
        using Report report = await CreateAsync(1, "Int32");
        report.Document.DataSources.Add(new() { Name = "Parents", Alias = "客户", Fields =
        [new() { Name = "Id", DataType = "Int32" }, new() { Name = "City", Alias = "城市", Path = "Address.City" }] });
        report.Document.DataSources[0].Fields.Add(new() { Name = "ParentId", DataType = "Int32" });
        report.Document.DataRelations.Add(new() { Name = "Owner", ChildDataSourceName = "Rows", ParentDataSourceName = "Parents", ChildColumns = "ParentId", ParentColumns = "Id" });
        report.RegisterData("Rows", new[] { 2 }, id => new Dictionary<string, object?> { ["Value"] = 1, ["ParentId"] = id });
        report.RegisterJsonData("Parents", """[{"Id":1,"Address":{"City":"错误第一行"}},{"Id":2,"Address":{"City":"正确城市"}}]""");
        report.Document.ScriptCode = "object Read() { Parameters.Set(\"ByAlias\", Report.GetColumnValueNullable(\"Rows.客户.城市\")); Parameters.Set(\"ByRelation\", Report.GetColumnValue(\"Rows.Owner.City\")); return 1; }";
        await report.PrepareAsync(); Assert.Equal("正确城市", report.GetParameterValue("ByAlias")); Assert.Equal("正确城市", report.GetParameterValue("ByRelation"));
    }

    private static async Task<Report> CreateAsync(object? value, string type)
    {
        Report report = await Report.FromStringAsync(Template); report.Document.DataSources[0].Fields[0].DataType = type;
        report.RegisterData("Rows", new object?[] { value }, item => new Dictionary<string, object?> { ["Value"] = item });
        report.Document.ScriptCode = "object Read() { Parameters.Set(\"Normal\", Report.GetColumnValue(\"Rows.Value\")); Parameters.Set(\"Nullable\", Report.GetColumnValueNullable(\"Rows.Value\")); return 1; }";
        report.AllowScriptExecution = true; return report;
    }

    /// <summary>禁用字段/未知列不误报默认值，限定列名不接受仅字段名或空白。</summary>
    [Fact]
    public async Task DisabledAndInvalidColumnsRemainMissing()
    {
        using Report report = await CreateAsync(null, "Decimal"); report.Document.DataSources[0].Fields[0].Enabled = false;
        report.Document.ScriptCode = "object Read() { Parameters.Set(\"Normal\", Report.GetColumnValue(\"Rows.Value\")); Parameters.Set(\"Empty\", Report.GetColumnValue(\" \")); Parameters.Set(\"Bare\", Report.GetColumnValue(\"Value\")); return 1; }";
        await report.PrepareAsync(); Assert.Null(report.GetParameterValue("Normal")); Assert.Null(report.GetParameterValue("Empty")); Assert.Null(report.GetParameterValue("Bare"));
    }

    /// <summary>空父匹配仍是已知列的null，可空入口保留null，普通入口按字段类型零化；禁用关系后变为未知路径。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingParentAndDisabledRelationAreNotAnotherParentsFirstRow(bool disabled)
    {
        using Report report = await CreateAsync(42, "Int32");
        report.Document.DataSources.Add(new() { Name = "Parents", Fields = [new() { Name = "Id", DataType = "Int32" }, new() { Name = "Money", DataType = "Decimal" }] });
        report.Document.DataRelations.Add(new() { Name = "Owner", ChildDataSourceName = "Rows", ParentDataSourceName = "Parents", ChildColumns = "Value", ParentColumns = "Id", Enabled = !disabled });
        report.RegisterJsonData("Parents", """[{"Id":1,"Money":999}]""");
        report.Document.ScriptCode = "object Read() { Parameters.Set(\"Normal\", Report.GetColumnValue(\"Rows.Owner.Money\")); Parameters.Set(\"Nullable\", Report.GetColumnValueNullable(\"Rows.Owner.Money\")); return 1; }";
        await report.PrepareAsync(); Assert.Equal(disabled ? null : (object)0m, report.GetParameterValue("Normal")); Assert.Null(report.GetParameterValue("Nullable"));
    }

    /// <summary>未知转换保留原业务值，溢出不伪造成功；跨结束作用域的桥不能继续读历史列。</summary>
    [Fact]
    public async Task ConversionFailureAndHostExpirationStayExplicit()
    {
        using Report invalid = await CreateAsync("不能转为金额", "Decimal"); await invalid.PrepareAsync();
        Assert.Equal("不能转为金额", invalid.GetParameterValue("Normal"));
        using Report overflow = await CreateAsync(long.MaxValue, "Int32");
        await Assert.ThrowsAsync<ReportScriptException>(() => overflow.PrepareAsync()); Assert.False(overflow.IsPrepared);
        using Report captured = await CreateAsync(1, "Int32");
        captured.Document.ScriptCode = "object Read() { Parameters.Set(\"Bridge\", Report); return 1; }";
        await captured.PrepareAsync();
        IReportScriptHost bridge = Assert.IsAssignableFrom<IReportScriptHost>(captured.GetParameterValue("Bridge"));
        Assert.Throws<InvalidOperationException>(() => bridge.GetColumnValue("Rows.Value"));
    }
}
