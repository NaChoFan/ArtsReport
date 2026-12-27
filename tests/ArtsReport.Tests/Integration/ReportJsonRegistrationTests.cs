using System.Text;
using ArtsReport.Core;
using ArtsReport.Data;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Printing.Core;

namespace ArtsReport.Tests.Integration;

/// <summary>真实宿主JSON注册覆盖模板SQL、保持模板/绑定隔离且支持更换数据来源。</summary>
public sealed class ReportJsonRegistrationTests
{
    private const string Template = """
        {"name":"运行时注册","dataConnections":[{"name":"Db","provider":"MsSqlDataConnection","connectionString":"Server=never-used;Database=never-used;"}],"dataSources":[{"name":"Orders","kind":"Sql","connectionName":"Db","query":"SELECT Name, Amount FROM Orders","fields":[{"name":"Name"},{"name":"Amount","dataType":"Decimal"}]}],"pages":[{"name":"Page1","bands":[{"name":"Data1","kind":"Data","dataSourceName":"Orders","height":12,"components":[{"$type":"text","name":"Name1","width":80,"height":10,"expression":"[Fields.Name]"},{"$type":"text","name":"Amount1","left":90,"width":50,"height":10,"expression":"[Fields.Amount]"}]}]}]}
        """;

    /// <summary>三格式替换后保留JSON注册，保存仍是原SQL定义，不泄漏运行时订单正文。</summary>
    [Theory]
    [InlineData("report.json")]
    [InlineData("report.xml")]
    [InlineData("report.frx")]
    public async Task JsonSurvivesTemplateReplacementWithoutBeingSaved(string fileName)
    {
        using Report report = new(); await report.LoadContentAsync(Template, "sql.json");
        report.RegisterJsonData("orders", "[{\"Name\":\"宿主JSON订单\",\"Amount\":12.5}]");
        string html = await HtmlAsync(report); Assert.Contains("宿主JSON订单", html); Assert.Contains("12.5", html);
        string saved = await report.SaveContentAsync(fileName);
        Assert.DoesNotContain("宿主JSON订单", saved);
        Assert.Equal(ReportDataSourceKind.Sql, report.Document.DataSources[0].Kind);
        Assert.Equal("SELECT Name, Amount FROM Orders", report.Document.DataSources[0].Query);
        await report.LoadContentAsync(saved, fileName);
        Assert.Contains("宿主JSON订单", await HtmlAsync(report));
    }

    /// <summary>两种注册模式使用最后一次有效注册，不能遗留同名双绑定或继续查询SQL。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LastValidRegistrationWins(bool jsonLast)
    {
        using Report report = new(); await report.LoadContentAsync(Template, "sql.json");
        void Object() => report.RegisterData("Orders", new[] { "对象订单" }, name => new Dictionary<string, object?> { ["Name"] = name, ["Amount"] = 3m });
        void Json() => report.RegisterJsonData("Orders", "[{\"Name\":\"JSON订单\",\"Amount\":4}]");
        if (jsonLast) { Object(); Json(); } else { Json(); Object(); }
        string html = await HtmlAsync(report);
        Assert.Contains(jsonLast ? "JSON订单" : "对象订单", html);
        Assert.DoesNotContain(jsonLast ? "对象订单" : "JSON订单", html);
    }

    /// <summary>注册参数校验失败不得删除另一种已生效的数据来源。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task InvalidRegistrationDoesNotRemovePreviousBinding(bool jsonFirst)
    {
        using Report report = new(); await report.LoadContentAsync(Template, "sql.json");
        if (jsonFirst)
        {
            report.RegisterJsonData("Orders", "[{\"Name\":\"保留JSON\"}]");
            Assert.Throws<ArgumentNullException>(() => report.RegisterData<string>("Orders", null!, name => new Dictionary<string, object?> { ["Name"] = name }));
        }
        else
        {
            report.RegisterData("Orders", new[] { "保留对象" }, name => new Dictionary<string, object?> { ["Name"] = name });
            Assert.Throws<ArgumentNullException>(() => report.RegisterJsonData("Orders", null!));
        }
        Assert.Contains(jsonFirst ? "保留JSON" : "保留对象", await HtmlAsync(report));
    }

    /// <summary>注册不解析JSON，Prepare明确报错而不是回退原SQL；已释放实例拒绝注册。</summary>
    [Fact]
    public async Task InvalidJsonIsDeferredAndDisposedInstanceRejectsRegistration()
    {
        Report report = new(); await report.LoadContentAsync(Template, "sql.json");
        report.RegisterJsonData("Orders", "not-json");
        await Assert.ThrowsAsync<ReportDataSourceException>(() => report.PrepareAsync());
        report.Dispose();
        Assert.Throws<ObjectDisposedException>(() => report.RegisterJsonData("Orders", "[]"));
    }

    /// <summary>业务数据刷新不缓存上次解析的内容。</summary>
    [Fact]
    public async Task ReregistrationRefreshesData()
    {
        using Report report = new(); await report.LoadContentAsync(Template, "sql.json");
        report.RegisterJsonData("Orders", "[{\"Name\":\"旧订单\"}]"); Assert.Contains("旧订单", await HtmlAsync(report));
        report.RegisterJsonData("Orders", "[{\"Name\":\"新订单\"}]");
        string html = await HtmlAsync(report); Assert.Contains("新订单", html); Assert.DoesNotContain("旧订单", html);
    }

    /// <summary>支持宿主先登记正文再加载模板，不要求运行数据写入模板定义。</summary>
    [Fact]
    public async Task JsonMayBeRegisteredBeforeTemplateLoad()
    {
        using Report report = new(); report.RegisterJsonData("Orders", "[{\"Name\":\"预注册订单\"}]");
        await report.LoadContentAsync(Template, "sql.json");
        Assert.Contains("预注册订单", await HtmlAsync(report));
    }

    /// <summary>注册JSON贯通PDF打印编排；仅注入离线接收器，不访问系统打印机。</summary>
    [Fact]
    public async Task RegisteredJsonReachesPdfPrintAdapter()
    {
        OfflinePrinter printer = new();
        using Report report = new(printing: printer); await report.LoadContentAsync(Template, "sql.json");
        report.RegisterJsonData("Orders", "[{\"Name\":\"离线打印订单\",\"Amount\":12.5}]");
        PrintResult result = await report.PrintAsync(new() { PrinterName = "离线测试后端" });
        Assert.True(result.Success); Assert.Equal(1, printer.Calls);
    }

    private sealed class OfflinePrinter : IPrintService
    {
        internal int Calls { get; private set; }
        public Task<IReadOnlyList<PrinterInfo>> GetPrintersAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PrinterInfo>>([]);
        public async Task<PrintResult> PrintAsync(PrintJob job, CancellationToken cancellationToken = default)
        {
            byte[] pdf = await File.ReadAllBytesAsync(job.FilePath, cancellationToken);
            Assert.True(pdf.AsSpan().StartsWith("%PDF"u8)); Assert.Equal("离线测试后端", job.Options.PrinterName);
            Calls++; return new PrintResult(true, "仅离线接收PDF，没有提交系统打印。");
        }
    }

    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
}
