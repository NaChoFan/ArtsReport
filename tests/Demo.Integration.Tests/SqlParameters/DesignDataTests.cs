using System.Data;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Integration;
using Demo.SqlParameters.Data;

namespace Demo.Integration.Tests.SqlParameters;

/// <summary>验证订单设计器独立接收模拟表或参数化查询的列和临时记录，测试不启动窗口或提交打印。</summary>
public sealed class DesignDataTests
{
    private const string Template = "orders.artsreport.json";

    /// <summary>从没有字典的模板起步时，模拟数据集能提供多张可用的表，并且不要求模板预先声明订单参数。</summary>
    /// <returns>验证数据字典、字段和保存隔离的任务。</returns>
    [Fact]
    public async Task BlankTemplateReceivesSampleTablesWithoutPersistingRows()
    {
        using var report = await Report.FromStringAsync("""{"name":"Blank","pages":[{"name":"Page1"}]}""");
        using var data = SampleOrders.Create(1002, 3);
        var header = data.Tables.Add("Header");
        header.Columns.Add("Customer", typeof(string));
        header.Rows.Add("SAMPLE_CUSTOMER");

        string preview = OrderDesignData.FromDataSet(report, data);
        await report.SetDesignerPreviewDataAsync(preview);
        using var json = JsonDocument.Parse(preview);
        var tables = json.RootElement.GetProperty("dataSources");
        Assert.Equal("模拟 · 便携印章", Assert.Single(tables.GetProperty("Items").EnumerateArray()).GetProperty("Name").GetString());
        Assert.Equal("SAMPLE_CUSTOMER", Assert.Single(tables.GetProperty("Header").EnumerateArray()).GetProperty("Customer").GetString());
        Assert.Empty(json.RootElement.GetProperty("parameters").EnumerateObject());
        string saved = await report.SaveContentAsync(Template);
        Assert.DoesNotContain("SAMPLE_CUSTOMER", saved);
        using var reopened = await Report.FromStringAsync(saved);
        Assert.Equal(2, reopened.Document.DataSources.Count);
        Assert.All(reopened.Document.DataSources, source => Assert.True(source.Enabled));
        Assert.Equal("Customer", Assert.Single(reopened.Document.FindDataSource("Header")!.Fields).Name);
    }

    /// <summary>多个查询共用模拟参数，禁用源不执行。后续源查询失败时，前面的结果不能提前写入字典。</summary>
    /// <returns>完成两个已启用源的参数绑定和查询失败检查。</returns>
    [Fact]
    public async Task QueriesUseTheSameParametersAndOnlyPublishCompleteResults()
    {
        using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, Template));
        var items = Assert.Single(report.Document.DataSources);
        items.Query = $"SELECT *, Quantity * 2 AS Twice FROM ({items.Query})";
        var summary = new ReportDataSource
        {
            Name = "SummaryData", Kind = ReportDataSourceKind.Sql, ConnectionName = "Sales",
            Query = "SELECT * FROM MissingTable", Enabled = true
        };
        report.Document.DataSources.Add(summary);
        report.Document.DataSources.Add(new ReportDataSource { Name = "Unused", Enabled = false });
        SalesDatabase.Configure(report);
        report.SetParameter("OrderId", 1002);
        report.SetParameter("MinQuantity", 3);
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => SalesDatabase.CreateDesignerDataAsync(report));
        Assert.DoesNotContain(items.Fields, field => field.Name == "Twice");

        summary.Query = $"SELECT SUM(Quantity) AS Pieces FROM ({items.Query})";
        summary.Parameters = items.Parameters;
        string preview = await SalesDatabase.CreateDesignerDataAsync(report);
        await report.SetDesignerPreviewDataAsync(preview);
        using var json = JsonDocument.Parse(preview);
        var tables = json.RootElement.GetProperty("dataSources");
        Assert.False(tables.TryGetProperty("Unused", out _));
        Assert.Equal(8, Assert.Single(tables.GetProperty("Items").EnumerateArray()).GetProperty("Twice").GetInt32());
        Assert.Equal(4, Assert.Single(tables.GetProperty("SummaryData").EnumerateArray()).GetProperty("Pieces").GetInt32());
    }

    /// <summary>在没有可用连接的情况下覆盖模板查询，设计器可读模拟值，保存后仍保留原查询与参数默认值。</summary>
    /// <returns>完成设计数据校验和模板内存往返的任务。</returns>
    [Fact]
    public async Task InjectedRowsLeaveSqlAndParameterDefaultsIntact()
    {
        using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, Template));
        report.CreateDbConnection = (_, _) => throw new InvalidOperationException("注入模式不应访问数据库。");
        report.SetParameter("OrderId", 1002);
        report.SetParameter("MinQuantity", 3);
        var source = Assert.Single(report.Document.DataSources);
        string? query = source.Query;
        using var data = new DataSet("Sales");
        var items = data.Tables.Add("Items");
        items.Columns.Add("Name", typeof(string));
        items.Columns.Add("Quantity", typeof(int));
        items.Columns.Add("Amount", typeof(decimal));
        items.Columns.Add("Memo", typeof(string));
        items.Rows.Add("SAMPLE_ONLY", 5, 12.35m, DBNull.Value);

        string preview = OrderDesignData.FromDataSet(report, data);
        await report.SetDesignerPreviewDataAsync(preview);
        using var json = JsonDocument.Parse(preview);
        var parameters = json.RootElement.GetProperty("parameters");
        Assert.Equal(1002, parameters.GetProperty("OrderId").GetInt32());
        Assert.Equal(3, parameters.GetProperty("MinQuantity").GetInt32());
        var row = Assert.Single(json.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray());
        Assert.Equal("SAMPLE_ONLY", row.GetProperty("Name").GetString());
        Assert.Equal(12.35m, row.GetProperty("Amount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("Memo").ValueKind);
        Assert.Contains(source.Fields, field => field.Name == "Memo");
        Assert.Equal("商品名称", Assert.Single(source.Fields, field => field.Name == "Name").DisplayName);

        string saved = await report.SaveContentAsync(Template);
        Assert.DoesNotContain("SAMPLE_ONLY", saved);
        using var reopened = await Report.FromStringAsync(saved);
        var original = Assert.Single(reopened.Document.DataSources);
        Assert.Equal(ReportDataSourceKind.Sql, original.Kind);
        Assert.Equal(query, original.Query);
        Assert.Equal(1001, reopened.GetParameterValue("OrderId"));
        Assert.Equal(1, reopened.GetParameterValue("MinQuantity"));
    }

    /// <summary>没有同名表时拒绝回退到 SQL，显式传入零行表时仍可从列结构设计版式。</summary>
    /// <returns>完成缺表拒绝与空表预览检查的任务。</returns>
    [Fact]
    public async Task EmptyDataTableSuppliesFieldsButMissingTableFails()
    {
        using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, Template));
        using var data = new DataSet("Sales");
        Assert.Throws<InvalidDataException>(() => OrderDesignData.FromDataSet(report, data));
        data.Tables.Add("Items").Columns.Add("LineNo", typeof(int));

        string preview = OrderDesignData.FromDataSet(report, data);
        await report.SetDesignerPreviewDataAsync(preview);
        using var json = JsonDocument.Parse(preview);
        Assert.Empty(json.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray());
        Assert.Contains(Assert.Single(report.Document.DataSources).Fields, field => field.Name == "LineNo");
    }

    /// <summary>查询条件过滤掉所有行时仍应识别新增的 SQL 列，并保留模板已设置的业务类型。</summary>
    /// <returns>完成本地只读查询、字段注册与设计器预览数据检查的任务。</returns>
    [Fact]
    public async Task EmptyQueryResultStillSuppliesNewFields()
    {
        using var report = await Report.FromFileAsync(Path.Combine(AppContext.BaseDirectory, Template));
        var source = Assert.Single(report.Document.DataSources);
        source.Query = $"SELECT *, Quantity * 2 AS DoubleQuantity FROM ({source.Query})";
        SalesDatabase.Configure(report);
        report.SetParameter("OrderId", 1002);
        report.SetParameter("MinQuantity", 99);

        string preview = await SalesDatabase.CreateDesignerDataAsync(report);
        await report.SetDesignerPreviewDataAsync(preview);
        using var json = JsonDocument.Parse(preview);
        Assert.Empty(json.RootElement.GetProperty("dataSources").GetProperty("Items").EnumerateArray());
        Assert.Contains(source.Fields, field => field.Name == "DoubleQuantity");
        Assert.Equal("Decimal", Assert.Single(source.Fields, field => field.Name == "Amount").DataType);
    }
}
