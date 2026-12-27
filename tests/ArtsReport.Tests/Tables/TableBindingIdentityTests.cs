using System.Collections;
using System.Data;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Tables;

/// <summary>运行源覆盖后旧ADO表身份必须退役；脱敏纯内存测试，不连接真实系统或打印。</summary>
public sealed class TableBindingIdentityTests
{
    /// <summary>所有覆盖入口在接受新绑定后拒绝旧DataRelation身份，而实际渲染只读取最后的新数据。</summary>
    [Theory]
    [InlineData("table")]
    [InlineData("view")]
    [InlineData("json")]
    [InlineData("enumerable")]
    [InlineData("projection")]
    [InlineData("dataset")]
    public async Task ReplacingBindingRetiresPreviousTableIdentity(string replacement)
    {
        using Report report = await CreateReportAsync();
        using DataSet previous = CreateData("旧行不得出现");
        using DataSet next = CreateData("新行必须出现");
        report.RegisterData(previous, "Clinic", true);
        DataRelation stale = CreateRelation(previous.Tables[0]);
        switch (replacement)
        {
            case "table": report.RegisterData(next.Tables[0], "Clinic.Rows"); break;
            case "view": report.RegisterData(next.Tables[0].DefaultView, "Clinic.Rows"); break;
            case "json": report.RegisterJsonData("Rows", """[{"Id":1,"ParentId":1,"Name":"新行必须出现"}]"""); break;
            case "enumerable": report.RegisterData((IEnumerable)new[] { NewRow() }, "Rows"); break;
            case "projection": report.RegisterData("Rows", new[] { 1 }, _ => NewRow()); break;
            default: report.RegisterData(next, "Clinic", true); break;
        }
        Assert.Throws<ArgumentException>(() => report.RegisterData(stale, "Stale.Relation"));
        Assert.Empty(report.Document.DataRelations);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("新行必须出现", html); Assert.DoesNotContain("旧行不得出现", html);
        if (replacement is "table" or "dataset")
        {
            report.RegisterData(CreateRelation(next.Tables[0]), "Current.Relation");
            Assert.Equal("Current.Relation", Assert.Single(report.Document.DataRelations).ReferenceName);
        }
    }

    /// <summary>参数/字段/整组预检失败发生在接受新绑定之前，必须保留旧表身份和真实运行数据。</summary>
    [Theory]
    [InlineData("null-json")]
    [InlineData("null-enumerable")]
    [InlineData("null-projection-source")]
    [InlineData("null-projection")]
    [InlineData("bad-table")]
    [InlineData("bad-dataset")]
    public async Task RejectedRegistrationKeepsPreviousIdentity(string invalid)
    {
        using Report report = await CreateReportAsync();
        using DataSet current = CreateData("有效旧行应保留");
        using DataSet next = CreateData("失败新行不得出现");
        report.RegisterData(current, "Clinic", true);
        Assert.ThrowsAny<ArgumentException>(() =>
        {
            switch (invalid)
            {
                case "null-json": report.RegisterJsonData("Rows", null!); break;
                case "null-enumerable": report.RegisterData((IEnumerable)null!, "Rows"); break;
                case "null-projection-source": report.RegisterData<int>("Rows", null!, _ => NewRow()); break;
                case "null-projection": report.RegisterData("Rows", new[] { 1 }, null!); break;
                case "bad-table":
                    next.Tables[0].Columns.Add("name"); report.RegisterData(next.Tables[0], "Clinic.Rows"); break;
                default:
                    next.Tables[0].Columns.Add("MustNotAppear");
                    DataTable bad = new("Bad"); bad.Columns.Add("X"); bad.Columns.Add("x"); next.Tables.Add(bad);
                    report.RegisterData(next, "Clinic", true); break;
            }
        });
        ReportDataSource source = Assert.Single(report.Document.DataSources);
        Assert.Equal(3, source.Fields.Count); Assert.True(source.Enabled);
        report.RegisterData(CreateRelation(current.Tables[0]), "Current.Relation");
        Assert.Single(report.Document.DataRelations);
        string html = await HtmlAsync(report);
        Assert.Contains("有效旧行应保留", html); Assert.DoesNotContain("失败新行不得出现", html);
    }

    /// <summary>同一表原本多域歧义，替换其中一个域后旧表仅属于剩余域；不能一次清空其他域的所有权。</summary>
    [Fact]
    public async Task RebindingOneDomainPreservesOtherDomainsAndResolvesAmbiguity()
    {
        using Report report = await CreateReportAsync(); using DataSet original = CreateData("原域"); using DataSet next = CreateData("新域");
        report.RegisterData(original, "First", true); report.RegisterData(original, "Second", true);
        DataRelation oldRelation = CreateRelation(original.Tables[0]);
        Assert.Throws<ArgumentException>(() => report.RegisterData(oldRelation, "Ambiguous"));
        report.RegisterData(next.Tables[0], "First.Rows");
        report.RegisterData(oldRelation, "Remaining"); report.RegisterData(CreateRelation(next.Tables[0]), "Replacement");
        string remainingSource = report.Document.DataSources.Single(source => source.ReferenceName == "Second.Rows").Name;
        string replacementSource = report.Document.DataSources.Single(source => source.ReferenceName == "First.Rows").Name;
        Assert.Equal(remainingSource, report.Document.DataRelations.Single(relation => relation.ReferenceName == "Remaining").ParentDataSourceName);
        Assert.Equal(replacementSource, report.Document.DataRelations.Single(relation => relation.ReferenceName == "Replacement").ParentDataSourceName);
        Assert.Equal(2, report.Document.DataSources.Count); Assert.NotEqual(remainingSource, replacementSource);
    }

    /// <summary>同一表重复注册到同一源保持幂等，不产生虚假多域歧义。</summary>
    [Fact]
    public async Task RepeatingSameTableRegistrationIsIdempotent()
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("当前行");
        report.RegisterData(data, "Clinic", true);
        report.RegisterData(data.Tables[0], "Clinic.Rows"); report.RegisterData(data.Tables[0], "Clinic.Rows");
        report.RegisterData(CreateRelation(data.Tables[0]), "Current");
        Assert.Single(report.Document.DataSources); Assert.Single(report.Document.DataRelations);
    }

    /// <summary>即使DataView仍来自同一个表，也只能使用该视图的数据，不能沿旧身份退回未过滤整表。</summary>
    [Fact]
    public async Task FilteredViewDoesNotKeepUnderlyingWholeTableIdentity()
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("视图可见行");
        data.Tables[0].Rows.Add(2, 2, "视图隐藏行不得出现");
        report.RegisterData(data, "Clinic", true);
        using DataView view = new(data.Tables[0]) { RowFilter = "Id = 1" };
        report.RegisterData(view, "Clinic.Rows");
        Assert.Throws<ArgumentException>(() => report.RegisterData(CreateRelation(data.Tables[0]), "MustReject"));
        string html = await HtmlAsync(report);
        Assert.Contains("视图可见行", html); Assert.DoesNotContain("视图隐藏行不得出现", html);
    }

    /// <summary>显式重新注册旧表会恢复其当前身份，同时清理覆盖它的JSON绑定，不形成永久黑名单。</summary>
    [Fact]
    public async Task ExplicitTableRegistrationRestoresEligibility()
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("恢复原表数据");
        report.RegisterData(data, "Clinic", true);
        report.RegisterJsonData("Rows", """[{"Name":"被替换的JSON"}]""");
        Assert.Throws<ArgumentException>(() => report.RegisterData(CreateRelation(data.Tables[0]), "BeforeRestore"));
        report.RegisterData(data.Tables[0], "Clinic.Rows");
        report.RegisterData(CreateRelation(data.Tables[0]), "AfterRestore");
        string html = await HtmlAsync(report);
        Assert.Contains("恢复原表数据", html); Assert.DoesNotContain("被替换的JSON", html);
    }

    /// <summary>表身份退役不偷偷清空已准备快照，缓存导出仍为原单据；重新Prepare才使用最新运行绑定。</summary>
    [Fact]
    public async Task RebindingDoesNotRewritePreparedSnapshot()
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("已准备原行");
        report.RegisterData(data, "Clinic", true); await report.PrepareAsync();
        var prepared = report.PreparedPages;
        report.RegisterJsonData("Rows", """[{"Name":"重新准备新行"}]""");
        Assert.Throws<ArgumentException>(() => report.RegisterData(CreateRelation(data.Tables[0]), "MustReject"));
        Assert.Same(prepared, report.PreparedPages);
        string cached = Encoding.UTF8.GetString((await report.RenderPreparedAsync(RenderFormat.Html)).Content);
        Assert.Contains("已准备原行", cached); Assert.DoesNotContain("重新准备新行", cached);
        string fresh = await HtmlAsync(report);
        Assert.Contains("重新准备新行", fresh); Assert.DoesNotContain("已准备原行", fresh);
    }

    /// <summary>Clear/成功加载清理旧表身份，重新注册可恢复；运行数据跨Load保留不等于ADO身份自动保留。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TemplateLifetimeClearsTableOwners(bool clear)
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("当前表");
        report.RegisterData(data, "Clinic", true);
        string saved = await report.SaveToStringAsync();
        if (clear) report.Clear(); else await report.LoadFromStringAsync(saved);
        Assert.Throws<ArgumentException>(() => report.RegisterData(CreateRelation(data.Tables[0]), "Stale"));
        report.RegisterData(data, "Clinic", true); report.RegisterData(CreateRelation(data.Tables[0]), "Current");
        Assert.Single(report.Document.DataRelations);
    }

    /// <summary>模板加载失败不切换当前文档，也不能提前清掉仍有效的表所有权。</summary>
    [Fact]
    public async Task FailedTemplateLoadPreservesCurrentTableOwner()
    {
        using Report report = await CreateReportAsync(); using DataSet data = CreateData("仍然有效");
        report.RegisterData(data, "Clinic", true);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => report.LoadContentAsync("{bad", "bad.json"));
        report.RegisterData(CreateRelation(data.Tables[0]), "Current");
        Assert.Contains("仍然有效", await HtmlAsync(report));
    }

    private static async Task<string> HtmlAsync(Report report)
        => Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);

    private static Dictionary<string, object?> NewRow() => new() { ["Id"] = 1, ["ParentId"] = 1, ["Name"] = "新行必须出现" };

    private static async Task<Report> CreateReportAsync()
    {
        Report report = await Report.FromStringAsync("""{"pages":[{"name":"Page1"}]}""");
        report.Document.Pages[0].Bands.Add(new() { Name = "RowsBand", Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 12,
            Components = [new TextObject { Name = "Value", Width = 150, Height = 10, Expression = "[Fields.Name]" }] });
        return report;
    }

    private static DataSet CreateData(string label)
    {
        DataSet data = new(); DataTable table = new("Rows");
        table.Columns.Add("Id", typeof(int)); table.Columns.Add("ParentId", typeof(int)); table.Columns.Add("Name");
        table.Rows.Add(1, 1, label); data.Tables.Add(table); return data;
    }

    private static DataRelation CreateRelation(DataTable table)
        => new("Self", table.Columns["Id"]!, table.Columns["ParentId"]!, false);
}
