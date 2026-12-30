using System.Text.Json;
using ArtsReport.Integration;
using ArtsReport.Layout;
using Demo.SqlParameters.Data;

namespace Demo.Integration.Tests.SqlParameters;

/// <summary>用实际的 sales.db 验证设计器元数据、临时数据与打印查询。</summary>
public sealed class OrderParametersTests
{
    private const string Template = "orders.artsreport.json";

    /// <summary>切换订单和数量下限，核对临时参数、商品顺序、打印合计及保存后的模板。</summary>
    /// <param name="orderId">传给模板的订单编号。</param>
    /// <param name="minQuantity">明细最少件数，超过所有行数量时应返回空表。</param>
    /// <param name="names">按行号排列的预期商品名，以逗号分隔。</param>
    /// <param name="cents">筛选后的预期总金额，单位为分。</param>
    /// <returns>完成两次取数及离线打印检查的任务。</returns>
    [Theory]
    [InlineData(1001, 1, "笔记本,签字笔,文件夹", 4650)]
    [InlineData(1002, 1, "便签纸,订书机", 4200)]
    [InlineData(1001, 2, "笔记本,签字笔", 3850)]
    [InlineData(1002, 5, "", 0)]
    public async Task DesignerAndPrintUseHostParameters(int orderId, int minQuantity, string names, int cents)
    {
        var printer = new OfflinePrinter();
        using var report = new Report(printing: printer);
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, Template));
        string original = await report.SaveContentAsync(Template);
        SalesDatabase.Configure(report);
        report.SetParameter("OrderId", orderId);
        report.SetParameter("MinQuantity", minQuantity);
        string preview = await SalesDatabase.CreateDesignerDataAsync(report);
        await report.SetDesignerPreviewDataAsync(preview);

        using var json = JsonDocument.Parse(preview);
        var parameters = json.RootElement.GetProperty("parameters");
        Assert.Equal(orderId, parameters.GetProperty("OrderId").GetInt32());
        Assert.Equal(minQuantity, parameters.GetProperty("MinQuantity").GetInt32());
        var rows = json.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray().ToArray();
        var expected = names.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected, rows.Select(row => row.GetProperty("Name").GetString()));
        Assert.Equal(cents / 100m, rows.Sum(row => row.GetProperty("Amount").GetDecimal()));
        Assert.Equal(original, await report.SaveContentAsync(Template));

        Assert.True((await report.PrintAsync()).Success);
        var printed = Assert.Single(printer.Layouts);
        var texts = Assert.Single(printed.Pages).Bands.SelectMany(band => band.Components)
            .ToLookup(component => component.SourceName, component => Assert.IsType<TextLayoutContent>(component.Content).Text);
        Assert.Equal(expected, texts["ItemName"]);
        Assert.Contains(orderId.ToString(), Assert.Single(texts["OrderNumber"]));
        Assert.Contains(minQuantity.ToString(), Assert.Single(texts["Minimum"]));
        Assert.Contains($"{rows.Length} 条明细", Assert.Single(texts["TotalLabel"]));
        if (rows.Length > 0)
        {
            Assert.Equal(rows.Sum(row => row.GetProperty("Quantity").GetInt32()).ToString(), Assert.Single(texts["TotalQuantity"]));
            Assert.Equal((cents / 100m).ToString("F2"), Assert.Single(texts["TotalAmount"]));
        }
    }

    /// <summary>从模板读取连接，按设计器的操作顺序测试数据库、浏览表并提取字段。</summary>
    /// <returns>通过实际 SQLite 驱动完成表、字段和 SQL 样本验证的任务。</returns>
    [Fact]
    public async Task DesignerCanBrowseBundledDatabase()
    {
        using var report = new Report(printing: new OfflinePrinter());
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, Template));
        SalesDatabase.Configure(report);
        var sales = Assert.Single(report.Document.DataConnections);
        string provider = sales.Provider;
        string connection = sales.ConnectionString;
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "sales.db")));
        Assert.Contains("sales.db", connection);
        Assert.True(report.EnableDatabaseConnections);
        var result = await report.TestDataConnectionAsync(provider, connection);
        Assert.True(result.Success, result.Message);
        var table = Assert.Single(await report.ListDataConnectionTablesAsync(provider, connection));
        Assert.Equal("OrderItems", table.Name);
        var columns = await report.ListDataConnectionColumnsAsync(provider, connection, table.Schema, table.Name);
        Assert.Equal(new[] { "OrderId", "LineNo", "Name", "Quantity", "UnitPriceCents" }, columns.Select(c => c.Name));

        var items = Assert.Single(report.Document.DataSources);
        var sample = await report.PreviewSqlQueryAsync(new()
        {
            Provider = provider,
            ConnectionString = connection,
            Query = items.Query,
            Parameters = items.Parameters,
            ParameterValues = new Dictionary<string, object?> { ["OrderId"] = 1002, ["MinQuantity"] = 3 }
        });
        Assert.Equal(new[] { "Name", "Quantity", "Amount" }, sample.Columns.Select(c => c.Name));
        Assert.Equal("便签纸", Assert.Single(sample.Rows)["Name"]);
        Assert.False((await report.TestDataConnectionAsync(provider, "Data Source=other.db")).Success);
    }

    /// <summary>只接受示例目录下的文件，错误的连接定义在查询和打印之前即被拒绝。</summary>
    /// <returns>完成连接限制检查的任务，测试不创建数据库文件。</returns>
    [Fact]
    public async Task RejectsOtherDatabaseFromTemplate()
    {
        var printer = new OfflinePrinter();
        using var report = new Report(printing: printer);
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, Template));
        Assert.Single(report.Document.DataConnections).ConnectionString = "Data Source=other.db";

        Assert.Throws<InvalidDataException>(() => SalesDatabase.Configure(report));
        Assert.False(report.EnableDatabaseConnections);
        Assert.Empty(printer.Layouts);
    }

    /// <summary>报表在设计和打印的公共配置步骤拒绝多条命令，不提交作业。</summary>
    /// <returns>完成模板检查的任务。</returns>
    [Fact]
    public async Task RejectsMultipleStatementsBeforePrinting()
    {
        var printer = new OfflinePrinter();
        using var report = new Report(printing: printer);
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, Template));
        Assert.Single(report.Document.DataSources).Query += "; SELECT 1";
        Assert.Throws<InvalidDataException>(() => SalesDatabase.Configure(report));
        Assert.False(report.EnableDatabaseConnections);
        Assert.Empty(printer.Layouts);
    }

    /// <summary>仅改变模板 SQL，验证打印不沿用旧设计器数据，重新设计也读取最新查询。</summary>
    /// <returns>完成旧快照、打印页和更新后快照核对的任务。</returns>
    [Fact]
    public async Task EditedTemplateQueryTakesEffectWithoutChangingHostCode()
    {
        var printer = new OfflinePrinter();
        using var report = new Report(printing: printer);
        await report.LoadAsync(Path.Combine(AppContext.BaseDirectory, Template));
        SalesDatabase.Configure(report);
        report.SetParameter("OrderId", 1001);
        report.SetParameter("MinQuantity", 1);
        string initial = await SalesDatabase.CreateDesignerDataAsync(report);
        await report.SetDesignerPreviewDataAsync(initial);
        using var before = JsonDocument.Parse(initial);
        Assert.Equal(3, before.RootElement.GetProperty("dataSources").GetProperty("Items").GetArrayLength());

        // 只改内存里的报表查询，不改磁盘上的共享模板或宿主参数。
        var source = Assert.Single(report.Document.DataSources);
        source.Query = $"SELECT * FROM ({source.Query}) WHERE Quantity = 3";
        Assert.True((await report.PrintAsync()).Success);
        var printed = Assert.Single(printer.Layouts);
        var cells = Assert.Single(printed.Pages).Bands.SelectMany(band => band.Components);
        var name = Assert.Single(cells, cell => cell.SourceName == "ItemName");
        Assert.Equal("签字笔", Assert.IsType<TextLayoutContent>(name.Content).Text);

        using var after = JsonDocument.Parse(await SalesDatabase.CreateDesignerDataAsync(report));
        var row = Assert.Single(after.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray());
        Assert.Equal("签字笔", row.GetProperty("Name").GetString());
    }
}
