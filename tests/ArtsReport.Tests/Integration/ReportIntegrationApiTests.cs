using System.Data;
using System.Text;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>常用接入入口的真实读写/绑定回归，无窗口、设备或打印调用。</summary>
public sealed class ReportIntegrationApiTests
{
    private const string Template = """
        {"name":"API接入","parameters":[{"name":"Caption","defaultValue":"默认参数"}],"dataSources":[{"name":"Items","kind":"Object"}],"pages":[{"name":"Page1","bands":[{"name":"Data","kind":"Data","height":12,"dataSourceName":"Items","components":[{"$type":"text","name":"Name","width":80,"height":10,"expression":"[Fields.Name]"},{"$type":"text","name":"Amount","left":85,"width":80,"height":10,"expression":"[Fields.Amount]"}]}]}]}
        """;

    /// <summary>三格式流往返保留模型且不关闭调用方流。</summary>
    [Theory]
    [InlineData("report.json")]
    [InlineData("report.xml")]
    [InlineData("report.frx")]
    public async Task StreamRoundTripLeavesStreamsOpen(string fileName)
    {
        using Report original = await CreateAsync();
        using MemoryStream output = new();
        await original.SaveAsync(output, fileName);
        Assert.True(output.CanWrite); Assert.True(output.Length > 0);
        output.Position = 0;
        using Report loaded = new();
        await loaded.LoadAsync(output, fileName);
        Assert.Equal("API接入", loaded.Document.Name); Assert.True(output.CanRead);
        string json = await loaded.SaveToStringAsync();
        using Report fromString = new(); await fromString.LoadFromStringAsync(json);
        Assert.Equal(loaded.Document.Name, fromString.Document.Name);
    }

    /// <summary>新流加载失败保持原文档，取消保存不应写出内容。</summary>
    [Fact]
    public async Task BadStreamAndCanceledSaveAreSafe()
    {
        using Report report = await CreateAsync();
        var before = report.Document;
        using MemoryStream bad = new(Encoding.UTF8.GetBytes("bad"));
        await Assert.ThrowsAnyAsync<Exception>(() => report.LoadAsync(bad, "bad.json"));
        Assert.Same(before, report.Document); Assert.True(bad.CanRead);
        using CancellationTokenSource canceled = new(); canceled.Cancel();
        using MemoryStream output = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SaveAsync(output, "report.json", canceled.Token));
        Assert.Equal(0, output.Length);
    }

    /// <summary>文件保存/加载真实往返，只操作本测试创建的独立文件。</summary>
    [Fact]
    public async Task FileSaveRoundTrips()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".artsreport.json");
        try
        {
            using Report source = await CreateAsync(); await source.SaveAsync(path);
            using Report loaded = new(); await loaded.LoadAsync(path);
            Assert.Equal(source.Document.Name, loaded.Document.Name);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    /// <summary>参数默认、大小写、显式null、未知定义新增及保存不泄露运行值。</summary>
    [Fact]
    public async Task ParameterApiPreservesRuntimeOverrides()
    {
        using Report report = await CreateAsync();
        Assert.Equal("默认参数", report.GetParameterValue("caption"));
        report.SetParameterValue("Caption", "运行值");
        Assert.Equal("运行值", report.GetParameterValue("CAPTION"));
        Assert.Equal("默认参数", report.GetParameter("Caption")!.DefaultValue);
        report.SetParameterValue("Caption", null); Assert.Null(report.GetParameterValue("Caption"));
        report.SetParameterValue("NewParameter", 12.5m);
        Assert.NotNull(report.GetParameter("newparameter")); Assert.Equal(12.5m, report.GetParameterValue("NewParameter"));
        Assert.Null(report.GetParameterValue("Missing"));
        string json = await report.SaveToStringAsync(); Assert.DoesNotContain("运行值", json);
        Assert.NotNull(report.GetDataSource("items")); Assert.Null(report.GetDataSource("missing"));
    }

    /// <summary>DataTable保持精确Decimal，注册之后的行更新在Prepare时读取。</summary>
    [Fact]
    public async Task TableRegistrationUsesTypedDeferredProjection()
    {
        using Report report = await CreateAsync();
        DataTable table = MakeTable();
        report.RegisterData(table, "Items");
        table.Rows.Add("后加入商品", 9007199254740993.25m);
        string html = await HtmlAsync(report);
        Assert.Contains("后加入商品", html); Assert.Contains("9007199254740993.25", html);
    }

    /// <summary>DataView不退回整表，实际过滤、排序和删除版本均由行视图决定。</summary>
    [Fact]
    public async Task ViewRegistrationHonorsViewSemantics()
    {
        using Report report = await CreateAsync();
        DataTable table = MakeTable(); table.Rows.Add("保留乙", 2m); table.Rows.Add("保留甲", 1m); table.Rows.Add("过滤商品", 0m);
        using DataView view = new(table) { RowFilter = "Amount > 0", Sort = "Amount ASC" };
        report.RegisterData(view, "Items");
        string html = await HtmlAsync(report);
        Assert.DoesNotContain("过滤商品", html);
        Assert.True(html.IndexOf("保留甲", StringComparison.Ordinal) < html.IndexOf("保留乙", StringComparison.Ordinal));
        table.AcceptChanges(); table.Rows[0].Delete(); view.RowFilter = ""; view.RowStateFilter = DataViewRowState.Deleted;
        html = await HtmlAsync(report); Assert.Contains("保留乙", html); Assert.DoesNotContain("保留甲", html);
    }

    /// <summary>最新有效注册替换旧JSON；失败注册不能清空已存在的有效绑定。</summary>
    [Fact]
    public async Task RegisterOverloadsPreserveExistingBindingOnFailure()
    {
        using Report report = await CreateAsync();
        report.RegisterJsonData("Items", """[{"Name":"旧JSON"}]""");
        DataTable table = MakeTable(); table.Rows.Add("表商品", DBNull.Value); report.RegisterData(table, "Items");
        Assert.Throws<ArgumentNullException>(() => report.RegisterData((DataTable)null!, "Items"));
        string html = await HtmlAsync(report); Assert.Contains("表商品", html); Assert.DoesNotContain("旧JSON", html);
        report.RegisterData(new[] { new Dictionary<string, object?> { ["Name"] = "序列商品", ["Amount"] = 3m } }, "Items");
        html = await HtmlAsync(report); Assert.Contains("序列商品", html); Assert.DoesNotContain("表商品", html);
    }

    /// <summary>注册不暗中启用禁用源，歧义列在更新绑定前明确拒绝。</summary>
    [Fact]
    public async Task RegistrationDoesNotEnableDisabledSource()
    {
        using Report report = await CreateAsync();
        report.GetDataSource("Items")!.Enabled = false;
        report.RegisterData(MakeTable(), "Items");
        Assert.False(report.GetDataSource("Items")!.Enabled);
        DataTable ambiguous = new(); ambiguous.Columns.Add("Name"); ambiguous.Columns.Add("name");
        Assert.Throws<ArgumentException>(() => report.RegisterData(ambiguous, "Items"));
    }

    /// <summary>文件保存预取消及格式失败不得截断已有文件。</summary>
    [Fact]
    public async Task FailedFileSaveKeepsExistingFile()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".frx");
        await File.WriteAllTextAsync(path, "原模板保留");
        try
        {
            using Report report = await CreateAsync();
            using CancellationTokenSource canceled = new(); canceled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.SaveAsync(path, canceled.Token));
            Assert.Equal("原模板保留", await File.ReadAllTextAsync(path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>数据源访问遵守别名优先，重复别名不能悄悄选错数据表。</summary>
    [Fact]
    public async Task DataSourceLookupUsesAliasAndRejectsAmbiguity()
    {
        using Report report = await CreateAsync();
        var source = report.GetDataSource("Items")!; source.Alias = "业务别名";
        Assert.Same(source, report.GetDataSource("业务别名"));
        report.Document.DataSources.Add(new() { Name = "Other", Alias = "业务别名" });
        Assert.Throws<InvalidOperationException>(() => report.GetDataSource("业务别名"));
    }

    private static DataTable MakeTable()
    { DataTable table = new("Items"); table.Columns.Add("Name", typeof(string)); table.Columns.Add("Amount", typeof(decimal)); return table; }
    private static async Task<Report> CreateAsync() { Report report = new(); await report.LoadFromStringAsync(Template); return report; }
    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
}
