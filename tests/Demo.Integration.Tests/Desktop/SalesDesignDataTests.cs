using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using Demo.WinForms.Data;

namespace Demo.Integration.Tests.Desktop;

/// <summary>通过公开包验证销售示例的设计数据，测试不需要桌面窗口或打印机。</summary>
public sealed class SalesDesignDataTests
{
    /// <summary>新建草稿、空白模板和销售清单都能从数据集中取得单价列，保存后不包含商品行。</summary>
    /// <param name="template">示例模板文件名，传入空值时使用尚未创建的 FRX 路径。</param>
    /// <returns>校验字段、明细行单价及保存内容的任务。</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("blank.artsreport.json")]
    [InlineData("desktop.artsreport.json")]
    public async Task DataSetSuppliesFieldsMissingFromTemplate(string? template)
    {
        var path = template is null
            ? Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.frx")
            : Path.Combine(AppContext.BaseDirectory, template);
        using var report = new Report();
        await report.LoadOrCreateAsync(path);
        Assert.Equal(path, report.FileName);
        Assert.Equal(template is not null, File.Exists(path));
        if (template != "desktop.artsreport.json") Assert.Empty(report.Document.DataSources);
        Assert.DoesNotContain(report.Document.DataSources.SelectMany(source => source.Fields), field => field.Name == "UnitPrice");
        using var data = SalesData.Create();
        report.RegisterData(data, "Sales", enableAllTables: true);
        var items = Assert.Single(report.Document.DataSources);
        Assert.True(items.Enabled);
        Assert.Equal("Sales.Items", items.ReferenceName);
        Assert.Equal(new[] { "Name", "Quantity", "Amount", "UnitPrice" }, items.Fields.Where(field => field.Enabled).Select(field => field.Name));

        // 将新字段放入明细带，验证报表直接取到两行单价。
        var details = report.Document.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data);
        details.DataSourceName = items.Name;
        details.Components.Add(new TextObject
        {
            Name = "Price", Expression = "[Items.UnitPrice]", Width = 38, Height = 10,
            NumberFormat = new() { UseLocale = false, DecimalDigits = 2 }
        });
        var layout = await report.PrepareAsync();
        var prices = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.SourceName == "Price")
            .Select(component => Assert.IsType<TextLayoutContent>(component.Content).Text);
        Assert.Equal(new[] { "15.00", "4.00" }, prices);
        var saved = await report.SaveContentAsync("sales.artsreport.json");
        Assert.Contains("UnitPrice", saved);
        Assert.DoesNotContain("精装笔记本", saved);
        Assert.DoesNotContain("中性签字笔", saved);
    }

    /// <summary>混合模板可补齐对象表字段并保留其他查询。</summary>
    /// <returns>检查空行表、字段保留和同一文档内独立数据源的任务。</returns>
    [Fact]
    public async Task MultipleSourcesCanReceiveFieldsWithoutPreviewRows()
    {
        using var report = await Report.FromStringAsync("""
            {"dataSources":[{"name":"Items","kind":"Object","fields":[{"name":"Name","displayName":"商品"}]},
            {"name":"Orders","kind":"Sql","query":"SELECT 1"}],"pages":[{}]}
            """);
        using var data = SalesData.Create();
        data.Clear();
        report.RegisterData(data, "Sales", enableAllTables: true);
        var items = report.Document.DataSources[0];
        Assert.Equal("商品", items.Fields.Single(field => field.Name == "Name").DisplayName);
        Assert.Contains(items.Fields, field => field.Enabled && field.Name == "UnitPrice");
        Assert.Equal(2, report.Document.DataSources.Count(source => source.Enabled));
        Assert.Equal("SELECT 1", report.Document.DataSources[1].Query);
        Assert.Empty(report.Document.DataSources[1].Fields);
    }

    /// <summary>同名 SQL 表明确属于其他注册域时，销售数据集使用独立的数据源。</summary>
    /// <returns>验证注册操作保留原查询和禁用状态的任务。</returns>
    [Fact]
    public async Task ExplicitReferenceKeepsOtherDomainSeparate()
    {
        using var report = await Report.FromStringAsync("""
            {"dataSources":[{"name":"Items","referenceName":"Other.Items","kind":"Sql","query":"SELECT 1","enabled":false}],"pages":[{}]}
            """);
        using var data = SalesData.Create();
        report.RegisterData(data, "Sales", enableAllTables: true);
        var query = report.Document.DataSources.Single(source => source.ReferenceName == "Other.Items");
        Assert.False(query.Enabled);
        Assert.Empty(query.Fields);
        Assert.Equal("SELECT 1", query.Query);
        var sales = Assert.Single(report.Document.DataSources, source => source.Enabled);
        Assert.Equal("Sales.Items", sales.ReferenceName);
        Assert.Contains(sales.Fields, field => field.Name == "UnitPrice");
    }
}
