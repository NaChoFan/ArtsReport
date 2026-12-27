using System.Collections;
using System.Collections.Frozen;
using System.Dynamic;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data.Objects;

/// <summary>对象显式字段路径的真实值读取，不使用网络、数据库、窗口或设备；与JSON已有路径规则核对。</summary>
public sealed class ObjectNestedFieldTests
{
    /// <summary>读取具体DTO的嵌套金额/可空值；共有中间getter同一行只读一次，未指定的嵌套getter不读。</summary>
    [Fact]
    public async Task DtoPathsPreserveExactClrValuesAndReadSharedMembersOnce()
    {
        HostRow host = new();
        var row = Assert.Single((await ResolveAsync(new[] { host }, Field("Money", "Customer.Amount"), Field("Optional", "customer.Optional"))).Rows);
        Assert.Equal(12345678901234567890.12345678m, Assert.IsType<decimal>(row.Get("Money")));
        Assert.Equal(row.Get("Money"), row.Get("Customer.Amount")); Assert.Null(row.Get("Optional"));
        Assert.Equal(1, host.CustomerReads); Assert.Equal(1, host.Details.AmountReads);
    }

    /// <summary>只读/普通字典和数据行可混合，完整扁平键优先；无反射路径同样保留Decimal。</summary>
    [Fact]
    public async Task DictionariesAndDataRowsUseCaseInsensitivePathsWithFlatPrecedence()
    {
        var child = new ReportDataRow(new Dictionary<string, object?> { ["Amount"] = 37.5m });
        var roots = new[] { new Dictionary<string, object?> { ["Customer"] = child, ["Customer.Amount"] = 19.25m } };
        var row = Assert.Single((await ResolveAsync(roots, Field("Money", "customer.amount"))).Rows);
        Assert.Equal(19.25m, row.Get("Money")); Assert.Equal(19.25m, row.Get("customer.amount"));
        roots[0].Remove("Customer.Amount"); row = Assert.Single((await ResolveAsync(roots, Field("Money", "customer.amount"))).Rows);
        Assert.Equal(37.5m, row.Get("Money")); Assert.Null(child.Get("Money"));
    }

    /// <summary>仅只读字典契约的嵌套节点不依赖反射；返回值和null保持实际CLR类型。</summary>
    [Fact]
    public async Task ReadOnlyDictionaryNodesDoNotNeedObjectReflection()
    {
        var child = new Dictionary<string, object?> { ["Amount"] = 17.25m, ["Optional"] = null }.ToFrozenDictionary();
        var root = new Dictionary<string, object?> { ["Customer"] = child }.ToFrozenDictionary();
        var row = Assert.Single((await ResolveAsync(new[] { root }, Field("Money", "Customer.Amount"), Field("Optional", "Customer.Optional"))).Rows);
        Assert.Equal(17.25m, row.Get("Money")); Assert.Null(row.Get("Optional"));
    }

    /// <summary>Expando等仅提供泛型字段字典的根行不能被误认为普通IEnumerable中间节点。</summary>
    [Fact]
    public async Task GenericDictionaryOnlyRootIsAccepted()
    {
        IDictionary<string, object?> root = new ExpandoObject(); root["Customer"] = new Dictionary<string, object?> { ["Amount"] = 18.5m };
        var row = Assert.Single((await ResolveAsync(new[] { root }, Field("Money", "Customer.Amount"))).Rows);
        Assert.Equal(18.5m, row.Get("Money"));
    }

    /// <summary>整行null产生显式空路径值；整行标量不提供字符串/数字实现属性作为嵌套对象。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(7)]
    [InlineData("scalar")]
    public async Task RootShapeHasExplicitObjectPathBehavior(object? root)
    {
        if (root is null)
        {
            var row = Assert.Single((await ResolveAsync(new object?[] { null }, Field("Money", "Customer.Amount"))).Rows);
            Assert.True(row.TryGet("Customer.Amount", out object? value)); Assert.Null(value); Assert.Null(row.Get("Money"));
        }
        else await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(new[] { root }, Field("Money", "Customer.Amount")));
    }

    /// <summary>缺失/null路径覆盖短名为null，不能回退同名顶层业务值；禁用路径不执行。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NullOrMissingPathDoesNotFallbackToTopLevelAlias(bool presentNull)
    {
        Dictionary<string, object?> root = new() { ["Money"] = 99m };
        if (presentNull) root["Customer"] = null;
        var row = Assert.Single((await ResolveAsync(new[] { root }, Field("Money", "Customer.Amount"), new() { Name = "Disabled", Path = "Customer..Bad", Enabled = false })).Rows);
        Assert.Null(row.Get("Money")); Assert.True(row.TryGet("Customer.Amount", out object? value)); Assert.Null(value); Assert.False(row.TryGet("Disabled", out _));
    }

    /// <summary>同名叶子只保留完整路径，各自金额不混淆，原顶层同名键不被后者覆盖。</summary>
    [Fact]
    public async Task AmbiguousLeafAliasesOnlyExposeFullPaths()
    {
        var root = new Dictionary<string, object?> { ["Amount"] = 99m, ["Customer"] = new Dictionary<string, decimal> { ["Amount"] = 2.5m }, ["Vendor"] = new Dictionary<string, decimal> { ["Amount"] = 4.5m } };
        var row = Assert.Single((await ResolveAsync(new[] { root }, Field("Amount", "Customer.Amount"), Field("Amount", "Vendor.Amount"))).Rows);
        Assert.Equal(99m, row.Get("Amount")); Assert.Equal(2.5m, row.Get("Customer.Amount")); Assert.Equal(4.5m, row.Get("Vendor.Amount"));
    }

    /// <summary>数组/非空标量中间节点不能被当成CLR容器反射，例如字符串Length或集合Count。</summary>
    [Theory]
    [InlineData("text")]
    [InlineData(7)]
    [InlineData(null)]
    public async Task NonObjectIntermediateIsRejected(object? value)
    {
        object current = value ?? new[] { 1, 2 };
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(new[] { new Dictionary<string, object?> { ["Customer"] = current } }, Field("Size", "Customer.Length")));
    }

    /// <summary>无效路径在源枚举之前拒绝；语法深度有界，不等进入业务getter才检查。</summary>
    [Theory]
    [InlineData("Customer..Amount")]
    [InlineData(".Customer")]
    public async Task InvalidPathsAreRejectedBeforeEnumeration(string path)
    {
        NeverEnumerate rows = new();
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(rows, Field("Money", path)));
        Assert.Equal(0, rows.Attempts);
    }

    /// <summary>嵌套对象公开setter/私有getter依然不可读，不退化为反射所有嵌套属性。</summary>
    [Fact]
    public async Task NestedPrivateGetterIsNotRead()
    {
        var row = Assert.Single((await ResolveAsync(new[] { new HostRow() }, Field("Secret", "Customer.Secret"))).Rows);
        Assert.Null(row.Get("Secret")); Assert.True(row.TryGet("Customer.Secret", out _));
    }

    /// <summary>声明路径可以穿过循环引用，但不自动递归；回到根时复用根投影，根/嵌套getter仍只读一次。</summary>
    [Fact]
    public async Task ExplicitCyclePathUsesCachedRootAndNestedMember()
    {
        HostRow host = new(); host.Details.Parent = host;
        var row = Assert.Single((await ResolveAsync(new[] { host }, Field("First", "Customer.Amount"), Field("Again", "Customer.Parent.Customer.Amount"))).Rows);
        Assert.Equal(row.Get("First"), row.Get("Again")); Assert.Equal(1, host.CustomerReads); Assert.Equal(1, host.Details.AmountReads);
    }

    /// <summary>只缓存当前行的业务值，同一对象出现在两行仍各读一次，后续解析不沿用旧值缓存。</summary>
    [Fact]
    public async Task GetterMemoizationDoesNotCrossRowsOrResolveCalls()
    {
        HostRow host = new();
        var table = await ResolveAsync(new[] { host, host }, Field("Money", "Customer.Amount"));
        Assert.Equal(2, table.Rows.Count); Assert.Equal(2, host.CustomerReads); Assert.Equal(2, host.Details.AmountReads);
        await ResolveAsync(new[] { host }, Field("Money", "Customer.Amount"));
        Assert.Equal(3, host.CustomerReads); Assert.Equal(3, host.Details.AmountReads);
    }

    /// <summary>短名的写出不成为其他路径的输入，绑定顺序不得改变实际宿主对象的读取结果。</summary>
    [Fact]
    public async Task GeneratedAliasesCannotChangeLaterPathInputs()
    {
        var root = new Dictionary<string, object?> { ["Alias"] = new Dictionary<string, decimal> { ["Value"] = 3m }, ["Customer"] = new Dictionary<string, decimal> { ["Amount"] = 2m } };
        var row = Assert.Single((await ResolveAsync(new[] { root }, Field("Alias", "Customer.Amount"), Field("Other", "Alias.Value"))).Rows);
        Assert.Equal(2m, row.Get("Alias")); Assert.Equal(3m, row.Get("Other")); Assert.IsType<Dictionary<string, decimal>>(root["Alias"]);
    }

    /// <summary>路径getter中取消会在该getter返回后观察到，不继续读后面的路径，也不返回半成品表。</summary>
    [Fact]
    public async Task CancellationAfterSelectedGetterStopsBinding()
    {
        using CancellationTokenSource canceled = new(); CancelingDetails child = new(canceled);
        ReportDataResolveOptions options = new(); options.ObjectSources["Rows"] = new[] { new Dictionary<string, object?> { ["Customer"] = child } };
        await Assert.ThrowsAsync<OperationCanceledException>(() => new ObjectDataSourceResolver().ResolveAsync(new()
        { Name = "Rows", Fields = [Field("Money", "Customer.Amount"), Field("Later", "Customer.Later")] }, options, canceled.Token));
        Assert.Equal(1, child.Reads); Assert.Equal(0, child.LaterReads);
    }

    /// <summary>非字符串或大小写歧义字典在嵌套层同样拒绝，不能按精确拼写选择一个值。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AmbiguousOrNonStringNestedDictionaryKeysAreRejected(bool ambiguous)
    {
        IDictionary child = ambiguous ? new Hashtable { ["Name"] = "private-value-a", ["name"] = "private-value-b" } : new Hashtable { [1] = "private-value-a" };
        ReportDataSourceException error = await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(new[] { new Dictionary<string, object?> { ["Customer"] = child } }, Field("Name", "Customer.Name")));
        Assert.DoesNotContain("private-value", error.ToString());
    }

    /// <summary>对象/JSON共享最多64段限制，路径超限时对象源尚未被枚举，避免无界遍历循环。</summary>
    [Fact]
    public async Task ExcessivePathDepthIsRejectedForBothInputs()
    {
        ReportDataField field = Field("Leaf", string.Join('.', Enumerable.Repeat("Node", 65)));
        NeverEnumerate rows = new();
        await Assert.ThrowsAsync<ReportDataSourceException>(() => ResolveAsync(rows, field)); Assert.Equal(0, rows.Attempts);
        await Assert.ThrowsAsync<ReportDataSourceException>(() => new JsonDataSourceResolver().ResolveAsync(new()
        { Name = "Rows", Source = "[{}]", Fields = [field] }, new()));
    }

    /// <summary>人工FRX嵌套Column经三格式保存后，真实DTO覆盖原Json来源并进入CSV/数值和日期XLSX。</summary>
    [Theory]
    [InlineData("frx")]
    [InlineData("json")]
    [InlineData("xml")]
    public async Task NativeColumnPathsReachCsvAndXlsxFromObjects(string format)
    {
        using Report seed = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-json-nested.frx"));
        using Report report = await Report.FromStringAsync(await seed.SaveToStringAsync("nested." + format));
        report.RegisterData((IEnumerable)new[] { new { Customer = new { Name = "对象嵌套客户", Amount = 12.5m, CreatedAt = new DateTime(2026, 10, 22, 13, 14, 15) } } }, "Orders");
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string csv = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Csv)).Content);
            Assert.Contains("对象嵌套客户", csv); Assert.Contains("12.5", csv); Assert.Contains("2026-10-22", csv);
            using MemoryStream content = new((await report.RenderPreparedAsync(RenderFormat.Xlsx)).Content);
            using ZipArchive zip = new(content, ZipArchiveMode.Read); using Stream sheetStream = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            XDocument sheet = XDocument.Load(sheetStream); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Assert.Contains("对象嵌套客户", sheet.ToString());
            string[] values = sheet.Descendants(ns + "v").Select(value => value.Value).ToArray(); Assert.Contains("12.5", values);
            Assert.Contains(values, value => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && Math.Abs(number - new DateTime(2026, 10, 22, 13, 14, 15).ToOADate()) < 1e-8);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    private static ReportDataField Field(string name, string path) => new() { Name = name, Path = path, DataType = "System.Decimal?" };
    private static Task<ReportDataTable> ResolveAsync(IEnumerable rows, params ReportDataField[] fields)
    {
        ReportDataResolveOptions options = new(); options.ObjectSources["Rows"] = rows;
        return new ObjectDataSourceResolver().ResolveAsync(new() { Name = "Rows", Fields = [.. fields] }, options);
    }
    private sealed class HostRow
    {
        internal Details Details { get; } = new();
        internal int CustomerReads { get; private set; }
        public Details Customer { get { CustomerReads++; return Details; } }
    }
    private sealed class Details
    {
        public HostRow? Parent { get; set; }
        internal int AmountReads { get; private set; }
        public decimal Amount { get { AmountReads++; return 12345678901234567890.12345678m; } }
        public decimal? Optional => null;
        public string Secret { private get => throw new InvalidOperationException("不得读取私有getter"); set { } }
        public string Unrequested => throw new InvalidOperationException("不得读取未声明嵌套属性");
    }
    private sealed class CancelingDetails(CancellationTokenSource canceled)
    {
        internal int Reads { get; private set; }
        internal int LaterReads { get; private set; }
        public decimal Amount { get { Reads++; canceled.Cancel(); return 12.5m; } }
        public string Later { get { LaterReads++; return "不得读取"; } }
    }
    private sealed class NeverEnumerate : IEnumerable
    {
        internal int Attempts { get; private set; }
        public IEnumerator GetEnumerator() { Attempts++; throw new InvalidOperationException("无效路径不得枚举数据"); }
    }
}
