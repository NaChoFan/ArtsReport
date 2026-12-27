using System.Collections;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>简单类型业务序列的Value列，保留实际CLR值，不把Length/Ticks等实现属性当业务列；全部离线。</summary>
public sealed class ScalarObjectSourceTests
{
    /// <summary>覆盖闭集标量；不包括任意自定义结构体，也不依赖业务类型反射。</summary>
    public static IEnumerable<object[]> Scalars => new object[][]
    {
        ["标量业务值"], [true], ['中'], [(sbyte)-3], [(byte)7], [(short)-12], [(ushort)12], [-42], [42u], [long.MinValue], [ulong.MaxValue],
        [1.25f], [1.25d], [12345678901234567890.12345678m], [new DateTime(2026, 10, 30, 12, 34, 56)],
        [new DateTimeOffset(2026, 10, 30, 12, 34, 56, TimeSpan.FromHours(8))], [TimeSpan.FromDays(2.5)],
        [new DateOnly(2026, 10, 30)], [new TimeOnly(12, 34, 56)], [Guid.Parse("11111111-2222-3333-4444-555555555555")],
        [Status.Booked], [new byte[] { 1, 2, 3 }],
    };

    /// <summary>字段发现不枚举行，解析后只有Value且保持原始值/类型，二进制行不展开为字节子行。</summary>
    [Theory]
    [MemberData(nameof(Scalars))]
    public async Task KnownScalarRowsHaveOneTypedValue(object value)
    {
        Array rows = Array.CreateInstance(value.GetType(), 1); rows.SetValue(value, 0);
        var field = Assert.Single(ObjectDataSchema.DiscoverFields(rows)); Assert.Equal("Value", field.Name); Assert.Equal(value.GetType().FullName, field.DataType);
        ReportDataRow row = Assert.Single((await ResolveAsync(rows)).Rows);
        Assert.Equal("Value", Assert.Single(row.FieldNames)); Assert.True(row.TryGet("Value", out object? actual));
        Assert.Equal(value.GetType(), actual!.GetType()); if (value is byte[]) Assert.Same(value, actual); Assert.Equal(value, actual);
    }

    /// <summary>强类型可空列表在空/非空时都发现同一Value声明，注册不枚举，null保留而不补零。</summary>
    [Fact]
    public async Task NullableGenericRowsKeepSchemaAndNullsWithoutEarlyEnumeration()
    {
        DeferredRows<decimal?> rows = new([null, 12345678901234567890.12345678m]);
        var field = Assert.Single(ObjectDataSchema.DiscoverFields(rows)); Assert.Equal("Value", field.Name); Assert.Equal("System.Decimal?", field.DataType); Assert.Equal(0, rows.Reads);
        rows.Allow = true; var table = await ResolveAsync(rows); Assert.Equal(2, table.Rows.Count);
        Assert.Null(table.Rows[0].Get("Value")); Assert.Equal(12345678901234567890.12345678m, table.Rows[1].Get("Value")); Assert.Equal(1, rows.Reads);
        Assert.Equal("System.Decimal?", Assert.Single(ObjectDataSchema.DiscoverFields(Array.Empty<decimal?>())).DataType);
    }

    /// <summary>直接字符串源沿既有单行归一化，不把字符串拆字符，也不反射Length。</summary>
    [Fact]
    public async Task DirectStringIsOneValueRatherThanCharacterRows()
    {
        var field = Assert.Single(ObjectDataSchema.DiscoverFields("整段字符串")); Assert.Equal("Value", field.Name); Assert.Equal("System.String", field.DataType);
        var row = Assert.Single((await ResolveAsync("整段字符串")).Rows); Assert.Equal("整段字符串", row.Get("Value")); Assert.False(row.TryGet("Length", out _));
    }

    /// <summary>原始byte数组作为外层IEnumerable是多个byte行；单行二进制应由byte[][]或明确投影提供。</summary>
    [Fact]
    public async Task ByteSequenceIsDifferentFromBinaryRow()
    {
        byte[] bytes = [4, 5]; var table = await ResolveAsync(bytes);
        Assert.Equal(2, table.Rows.Count); Assert.Equal((byte)4, table.Rows[0].Get("Value")); Assert.Equal((byte)5, table.Rows[1].Get("Value"));
        Assert.Equal("System.Byte", Assert.Single(ObjectDataSchema.DiscoverFields(bytes)).DataType);
    }

    /// <summary>不能因为是值类型就把任意宿主结构体改为标量，普通POCO/结构体公开属性投影不变。</summary>
    [Fact]
    public async Task CustomStructAndPocoStillUsePublicProperties()
    {
        var structure = Assert.Single((await ResolveAsync(new[] { new CustomAmount(12.5m) })).Rows);
        Assert.Equal(12.5m, structure.Get("Amount")); Assert.False(structure.TryGet("Value", out _));
        var poco = Assert.Single((await ResolveAsync(new[] { new { Name = "普通对象" } })).Rows); Assert.Equal("普通对象", poco.Get("Name")); Assert.False(poco.TryGet("Value", out _));
    }

    /// <summary>三格式的空字典模板经真实门面注册字符串列表，默认禁用保留，运行值不写模板，实际CSV/PNG使用Value。</summary>
    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    [InlineData("frx")]
    public async Task ValueRowsReachPreparedOutputAfterTemplateRoundTrip(string format)
    {
        const string seedJson = """{"dataSources":[{"name":"Rows","enabled":false,"kind":"Object"}],"pages":[{"bands":[{"kind":"Data","height":12,"dataSourceName":"Rows","components":[{"$type":"text","expression":"[Fields.Value]","width":60,"height":10}]}]}]}""";
        using Report seed = await Report.FromStringAsync(seedJson);
        using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("values." + format));
        DeferredRows<string> rows = new(["标量行甲", "标量行乙"]); report.RegisterData((IEnumerable)rows, "Rows");
        var source = Assert.Single(report.Document.DataSources); Assert.False(source.Enabled); Assert.Equal("Value", Assert.Single(source.Fields).Name); Assert.Equal(0, rows.Reads);
        Assert.DoesNotContain("标量行甲", await report.SaveToStringAsync()); Assert.Equal(0, rows.Reads); source.Enabled = true; rows.Allow = true;
        string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content); Assert.Contains("标量行甲", csv); Assert.Contains("标量行乙", csv); Assert.Equal(1, rows.Reads);
        rows.Allow = false; Assert.NotEmpty((await report.RenderPreparedAsync(RenderFormat.Png)).Content); Assert.Equal(1, rows.Reads);
    }

    /// <summary>Value的可空Decimal声明也约束后续JSON标量数组覆盖，金额不退为double。</summary>
    [Fact]
    public async Task DiscoveredValueTypeKeepsJsonOverridePrecision()
    {
        using Report report = await Report.FromStringAsync("""{"dataSources":[{"name":"Rows","kind":"Sql","source":"must-not-read","query":"must-not-run","enabled":false}],"pages":[{}]}""");
        report.RegisterData((IEnumerable)new decimal?[] { 1m }, "Rows"); var source = Assert.Single(report.Document.DataSources);
        Assert.Equal("System.Decimal?", Assert.Single(source.Fields).DataType); Assert.Equal("must-not-run", source.Query);
        ReportDataResolveOptions options = new(); options.InlineJsonSources["Rows"] = "[12345678901234567890.12345678,null]";
        source.Enabled = true; var context = await new ReportDataService().ResolveAsync(report.Document, options);
        var table = Assert.Single(context.Tables); Assert.Equal(12345678901234567890.12345678m, Assert.IsType<decimal>(table.Rows[0].Get("Value"))); Assert.Null(table.Rows[1].Get("Value"));
    }

    private static Task<ReportDataTable> ResolveAsync(IEnumerable rows)
    {
        ReportDataResolveOptions options = new(); options.ObjectSources["Rows"] = rows;
        return new ObjectDataSourceResolver().ResolveAsync(new() { Name = "Rows" }, options);
    }
    private enum Status { Booked }
    private readonly record struct CustomAmount(decimal Amount);
    private sealed class DeferredRows<T>(IEnumerable<T> rows) : IEnumerable<T>
    {
        internal bool Allow { get; set; }
        internal int Reads { get; private set; }
        public IEnumerator<T> GetEnumerator() { Reads++; if (!Allow) throw new InvalidOperationException("当前阶段不能枚举。"); return rows.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
