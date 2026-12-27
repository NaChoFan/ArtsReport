using System.Collections;
using System.Data;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>业务序列注册的字段发现与绑定保护；类型发现不枚举行或调用getter，禁止数据库/窗口/设备访问。</summary>
public sealed class BusinessObjectRegistrationTests
{
    /// <summary>空的强类型序列也能提供字段，新增源默认禁用，值/枚举行为不参与模板保存。</summary>
    [Fact]
    public async Task TypedSequenceCreatesDisabledSchemaWithoutReadingRows()
    {
        using Report report = await Report.FromStringAsync("{\"name\":\"对象注册\",\"pages\":[{}]}");
        DeferredRows<BusinessRow> rows = new([new()]);
        report.RegisterData((IEnumerable)rows, "Clinic.Rows");
        var source = Assert.Single(report.Document.DataSources);
        Assert.Equal("Clinic.Rows", source.ReferenceName); Assert.Equal("Rows", source.Name); Assert.False(source.Enabled);
        Assert.Equal(0, rows.Enumerations);
        Assert.Equal("System.Decimal", source.Fields.Single(field => field.Name == "Amount").DataType);
        Assert.Equal("System.Decimal?", source.Fields.Single(field => field.Name == "Optional").DataType);
        Assert.DoesNotContain(source.Fields, field => field.Name is "Secret" or "Item" or "StaticValue");
        string saved = await report.SaveToStringAsync(); Assert.DoesNotContain("runtime-only-row-value", saved); Assert.Equal(0, rows.Enumerations);
    }

    /// <summary>按内部名覆盖已注册ADO源时不改稳定域/查询/启用状态，旧表关系身份退役，金额与行读取延迟到准备。</summary>
    [Fact]
    public async Task ExistingInternalNameKeepsDomainAndUsesDeferredObjects()
    {
        using Report report = await Report.FromStringAsync("""{"name":"业务对象","dataSources":[{"name":"Rows","referenceName":"Clinic.Rows","kind":"Sql","source":"must-not-connect","query":"must-not-run","fields":[{"name":"Name","alias":"Label"}]}],"pages":[{"bands":[{"kind":"Data","dataSourceName":"Rows","height":12,"components":[{"$type":"text","expression":"[Fields.Name]","width":60,"height":10}]}]}]}""");
        DeferredRows<BusinessRow> rows = new([new()]);
        report.RegisterData((IEnumerable)rows, "Rows");
        var source = Assert.Single(report.Document.DataSources); Assert.Equal("Clinic.Rows", source.ReferenceName); Assert.Equal(ReportDataSourceKind.Sql, source.Kind);
        Assert.Equal("must-not-run", source.Query); Assert.True(source.Enabled); Assert.Equal("Label", source.Fields.Single(f => f.Name == "Name").Alias);
        Assert.Equal(0, rows.Enumerations); rows.AllowEnumeration = true;
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("runtime-only-row-value", html); Assert.Equal(1, rows.Enumerations);
    }

    /// <summary>公开setter/私有getter不得在反射行解析中泄露，索引器不读取；声明与实际解析使用同一成员规则。</summary>
    [Fact]
    public async Task ReflectionDoesNotReadPrivateGetters()
    {
        ReportDataResolveOptions options = new(); options.ObjectSources["Rows"] = new[] { new BusinessRow() };
        var table = await new ObjectDataSourceResolver().ResolveAsync(new() { Name = "Rows" }, options);
        var row = Assert.Single(table.Rows);
        Assert.Null(row.Get("Secret")); Assert.DoesNotContain("Secret", row.FieldNames);
        Assert.Equal(12345678901234567890.12345678m, row.Get("Amount"));
    }

    /// <summary>大小写歧义在模板/绑定修改前拒绝，原ADO表与行仍可用，不能为失败注册退役旧身份。</summary>
    [Fact]
    public async Task InvalidObjectSchemaPreservesOldTableRegistration()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{}]}");
        using DataSet data = new(); DataTable table = new("Rows"); table.Columns.Add("Id", typeof(int)); table.Columns.Add("ParentId", typeof(int)); table.Columns.Add("Name"); table.Rows.Add(1, 1, "old"); data.Tables.Add(table); report.RegisterData(table, "Rows");
        var before = Assert.Single(report.Document.DataSources); int fields = before.Fields.Count;
        Assert.Throws<ReportDataSourceException>(() => report.RegisterData((IEnumerable)new[] { new AmbiguousRow() }, "Rows"));
        Assert.Same(before, Assert.Single(report.Document.DataSources)); Assert.Equal(fields, before.Fields.Count);
        before.Enabled = true;
        DataRelation relation = new("Self", table.Columns["Id"]!, table.Columns["ParentId"]!, false);
        report.RegisterData(relation, "Clinic.Self"); Assert.Single(report.Document.DataRelations);
        report.Document.Pages[0].Bands.Add(new() { Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 12,
            Components = [new TextObject { Width = 50, Height = 10, Expression = "[Fields.Name]" }] });
        Assert.Contains("old", Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content));
    }

    /// <summary>字段字典不被当作Count/Keys/Values的业务对象架构，也不提前枚举字典行。</summary>
    [Fact]
    public async Task DictionaryRowsDoNotInventClrContainerFields()
    {
        using Report report = await Report.FromStringAsync("{\"pages\":[{}]}");
        DeferredRows<Dictionary<string, object?>> rows = new([new() { ["Amount"] = 37.5m }]);
        report.RegisterData((IEnumerable)rows, "Rows"); var source = Assert.Single(report.Document.DataSources);
        Assert.Empty(source.Fields); Assert.Equal(0, rows.Enumerations); Assert.False(source.Enabled);
    }

    /// <summary>真正空集合仍可发现DTO字段，宿主getter不执行，已有字段类型与计算表达式不被覆盖。</summary>
    [Fact]
    public async Task EmptyTypedRowsPreserveExistingFieldDefinitions()
    {
        using Report report = await Report.FromStringAsync("""{"dataSources":[{"name":"Rows","enabled":false,"fields":[{"name":"Amount","dataType":"Decimal","expression":"1+2","alias":"原类型"}]}]}""");
        report.RegisterData((IEnumerable)Array.Empty<BusinessRow>(), "Rows");
        var source = Assert.Single(report.Document.DataSources); Assert.False(source.Enabled);
        var amount = source.Fields.Single(field => field.Name == "Amount");
        Assert.Equal("Decimal", amount.DataType); Assert.Equal("1+2", amount.Expression); Assert.Equal("原类型", amount.Alias);
        Assert.Contains(source.Fields, field => field.Name == "Optional");
    }

    /// <summary>可空金额声明被JSON覆盖后仍保持Decimal精度与null，不因问号退回double推断。</summary>
    [Fact]
    public async Task NullableDiscoveredTypesKeepJsonOverridePrecision()
    {
        ReportDataSource source = new() { Name = "Rows", Kind = ReportDataSourceKind.Json, Source = "[{\"Amount\":12345678901234567890.12345678},{\"Amount\":null}]",
            Fields = [new() { Name = "Amount", DataType = "System.Decimal?" }] };
        var table = await new JsonDataSourceResolver().ResolveAsync(source, new());
        Assert.Equal(12345678901234567890.12345678m, Assert.IsType<decimal>(table.Rows[0].Get("Amount"))); Assert.Null(table.Rows[1].Get("Amount"));
    }

    /// <summary>非object值字典使用实际字符串键，不能把Count/Keys等容器属性当字段，Decimal仍不降精度。</summary>
    [Fact]
    public async Task NonGenericDictionaryContractKeepsTypedValues()
    {
        var rows = new[] { new Dictionary<string, decimal> { ["Amount"] = 12345678901234567890.12345678m } };
        using Report report = await Report.FromStringAsync("{\"pages\":[{}]}"); report.RegisterData((IEnumerable)rows, "Rows");
        Assert.Empty(Assert.Single(report.Document.DataSources).Fields);
        ReportDataResolveOptions options = new(); options.ObjectSources["Rows"] = rows;
        var table = await new ObjectDataSourceResolver().ResolveAsync(new() { Name = "Rows" }, options);
        Assert.Equal(12345678901234567890.12345678m, Assert.Single(table.Rows).Get("Amount"));
    }

    private sealed class BusinessRow
    {
        public string Name => "runtime-only-row-value";
        public decimal Amount => 12345678901234567890.12345678m;
        public decimal? Optional => null;
        public string Secret { private get => "must-not-project"; set { } }
        public string this[int index] => throw new InvalidOperationException("不得读取索引器");
        public static string StaticValue => throw new InvalidOperationException("不得读取静态属性");
    }
    private sealed class AmbiguousRow { public string Name => "A"; public string name => "B"; }
    private sealed class DeferredRows<T>(IEnumerable<T> rows) : IEnumerable<T>
    {
        internal int Enumerations { get; private set; }
        internal bool AllowEnumeration { get; set; }
        public IEnumerator<T> GetEnumerator() { Enumerations++; if (!AllowEnumeration) throw new InvalidOperationException("注册期间不得枚举行"); return rows.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
