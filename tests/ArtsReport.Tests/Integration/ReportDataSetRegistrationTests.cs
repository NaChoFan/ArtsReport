using System.Data;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Integration;

/// <summary>数据集注册的字典发现、域隔离、失败保护与实际运行绑定，不访问数据库或打印。</summary>
public sealed class ReportDataSetRegistrationTests
{
    /// <summary>四个重载使用同一实现，默认域固定Data；false保持新表禁用，true明确启用。</summary>
    [Theory]
    [InlineData(0, "Data.Items", false)]
    [InlineData(1, "Data.Items", true)]
    [InlineData(2, "Clinic.Items", false)]
    [InlineData(3, "Clinic.Items", true)]
    public async Task DataSetOverloadsDiscoverSchema(int overload, string reference, bool enabled)
    {
        using Report report = await EmptyAsync(); using DataSet data = MakeDataSet("新增商品");
        switch (overload)
        {
            case 0: report.RegisterData(data); break;
            case 1: report.RegisterData(data, true); break;
            case 2: report.RegisterData(data, "Clinic"); break;
            default: report.RegisterData(data, "Clinic", true); break;
        }
        ReportDataSource source = Assert.Single(report.Document.DataSources);
        Assert.Equal(reference, source.ReferenceName); Assert.Equal(enabled, source.Enabled);
        Assert.Equal("System.Decimal", source.Fields.Single(field => field.Name == "Amount").DataType);
        AddDetail(report, source.Name);
        if (!enabled) source.Enabled = true;
        Assert.Contains("新增商品", await HtmlAsync(report));
    }

    /// <summary>已有ReferenceName映射优先，内部名称/别名保持，重复注册不生成新字典。</summary>
    [Fact]
    public async Task ExistingSourceIdentityAndEnableStateArePreserved()
    {
        using Report report = await EmptyAsync(); using DataSet data = MakeDataSet("引用商品");
        ReportDataSource source = new() { Name = "Internal", Alias = "界面别名", ReferenceName = "Clinic.Items", Enabled = false, Kind = ReportDataSourceKind.Sql, Source = "不得连接" };
        report.Document.DataSources.Add(source); AddDetail(report, source.Name);
        report.RegisterData(data, "Clinic"); Assert.False(source.Enabled);
        report.RegisterData(data, "Clinic", true); Assert.True(source.Enabled);
        Assert.Same(source, Assert.Single(report.Document.DataSources));
        Assert.Equal(ReportDataSourceKind.Sql, source.Kind); Assert.Equal("不得连接", source.Source);
        Assert.Contains("引用商品", await HtmlAsync(report));
    }

    /// <summary>两个域都包含Items时生成独立内部名，不覆盖先注册域的运行绑定。</summary>
    [Fact]
    public async Task DistinctDataSetNamespacesCannotStealTables()
    {
        using Report report = await EmptyAsync(); using DataSet first = MakeDataSet("第一域商品"); using DataSet second = MakeDataSet("第二域商品");
        report.RegisterData(first, "First", true); report.RegisterData(second, "Second", true);
        Assert.Equal(2, report.Document.DataSources.Count);
        foreach (ReportDataSource source in report.Document.DataSources) AddDetail(report, source.Name);
        string html = await HtmlAsync(report); Assert.Contains("第一域商品", html); Assert.Contains("第二域商品", html);
    }

    /// <summary>整组最后一张表字段歧义时，不提交前面已验证的表或启用状态。</summary>
    [Fact]
    public async Task InvalidDataSetDoesNotPartiallyRegister()
    {
        using Report report = await EmptyAsync(); using DataSet data = MakeDataSet("不得出现");
        DataTable bad = new("Bad"); bad.Columns.Add("Name"); bad.Columns.Add("name"); data.Tables.Add(bad);
        Assert.Throws<ArgumentException>(() => report.RegisterData(data, "Clinic", true));
        Assert.Empty(report.Document.DataSources); Assert.Empty(report.Document.DataRelations);
    }

    /// <summary>复合关系保留真实列名而非Caption，父子映射到当前注册域的内部源。</summary>
    [Fact]
    public async Task RelationsUseInternalSourcesAndCompositeKeys()
    {
        using Report report = await EmptyAsync(); using DataSet data = MakeDataSet("父项");
        DataTable parent = data.Tables[0]; parent.Columns.Add("Key", typeof(int)); parent.Columns.Add("Partition", typeof(int)); parent.Rows[0]["Key"] = 1; parent.Rows[0]["Partition"] = 0;
        DataTable child = new("Details"); child.Columns.Add("Key", typeof(int)); child.Columns.Add("Name"); child.Columns.Add("Partition", typeof(int)); child.Rows.Add(1, "子项", 0); data.Tables.Add(child);
        parent.Columns["Key"]!.Caption = "不是列名";
        DataRelation relation = new("ItemsDetails", [parent.Columns["Partition"]!, parent.Columns["Key"]!], [child.Columns["Partition"]!, child.Columns["Key"]!], false); data.Relations.Add(relation);
        report.RegisterData(data, "Clinic", true);
        ReportDataRelation registered = Assert.Single(report.Document.DataRelations);
        Assert.Equal("Clinic.ItemsDetails", registered.Name); Assert.Equal("Partition,Key", registered.ParentColumns);
        Assert.False(registered.Enabled);
        registered.Enabled = true; report.RegisterData(data, "Clinic"); Assert.True(registered.Enabled);
        report.RegisterData(relation, "Explicit"); Assert.Equal(2, report.Document.DataRelations.Count);
        Assert.Equal(report.Document.DataSources.Single(source => source.ReferenceName == "Clinic.Items").Name, registered.ParentDataSourceName);
        report.Document.Pages[0].Bands.Add(new() { Name = "ChildBand", Kind = ReportBandKind.Data, DataSourceName = registered.ChildDataSourceName, Height = 12,
            Components = [new TextObject { Name = "ChildName", Width = 70, Height = 10, Expression = "[Fields.Name]" },
                new TextObject { Name = "ParentName", Left = 75, Width = 70, Height = 10, Expression = "[Fields." + registered.ParentDataSourceName + ".Name]" }] });
        string html = await HtmlAsync(report); Assert.Contains("子项", html); Assert.Contains("父项", html);
    }

    /// <summary>关系不猜测未注册表，也不把一个宿主表在多个注册域的身份随意选一个。</summary>
    [Fact]
    public async Task RelationRequiresUniqueRegisteredTables()
    {
        using Report report = await EmptyAsync();
        using DataSet data = MakeDataSet("商品"); DataTable table = data.Tables[0];
        table.Columns.Add("ParentName");
        DataRelation relation = new("Self", table.Columns["ParentName"]!, table.Columns["Name"]!, false);
        Assert.Throws<ArgumentException>(() => report.RegisterData(relation, "Self"));
        report.RegisterData(table, "First"); report.RegisterData(table, "Second");
        Assert.Throws<ArgumentException>(() => report.RegisterData(relation, "Self"));
    }

    private static DataSet MakeDataSet(string name)
    {
        DataSet data = new(); DataTable table = new("Items"); table.Columns.Add("Name"); table.Columns.Add("Amount", typeof(decimal));
        table.Rows.Add(name, 12.5m); data.Tables.Add(table); return data;
    }
    private static async Task<Report> EmptyAsync() { Report report = new(); await report.LoadFromStringAsync("{\"name\":\"数据集\",\"pages\":[{\"name\":\"Page1\"}]}"); return report; }
    private static void AddDetail(Report report, string source)
        => report.Document.Pages[0].Bands.Add(new() { Name = source + "Band", Kind = ReportBandKind.Data, Height = 12, DataSourceName = source,
            Components = [new TextObject { Name = source + "Text", Width = 100, Height = 10, Expression = "[Fields.Name]" }] });
    private static async Task<string> HtmlAsync(Report report) => Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
}
