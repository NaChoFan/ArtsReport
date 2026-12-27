using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer.Expressions;

/// <summary>关系元数据诊断不读取父行，不把架构匹配当成实际父行存在；点号直接字段保持优先。</summary>
public sealed class DesignerRelatedReferenceTests
{
    private static ReportDocument Create()
    {
        ReportDocument report = new();
        report.DataSources.Add(new() { Name = "Orders", Fields = [new() { Name = "CustomerId", DataType = "Int32" }, new() { Name = "Name" }] });
        report.DataSources.Add(new() { Name = "Customers", Alias = "客户显示名", Fields = [new() { Name = "Id", DataType = "Int32" }, new() { Name = "Name" }, new() { Name = "City", Path = "Address.City" }] });
        report.DataRelations.Add(new() { Name = "CustomerLink", ReferenceName = "StableHostReference", ChildDataSourceName = "Orders", ParentDataSourceName = "Customers", ChildColumns = "CustomerId", ParentColumns = "Id" });
        return report;
    }

    private static DesignerExpressionReferenceIssue Check(ReportDocument report, string path) =>
        Assert.Single(DesignerExpressionReferences.Check(report, "Orders", $"[Fields.{path}]"));

    /// <summary>父内部名/关系Name均匹配；存在元数据仅说明需预览验证父行，不伪装已经读取记录。</summary>
    [Theory]
    [InlineData("Customers.Name")]
    [InlineData("CustomerLink.Name")]
    public void KnownRelationRequiresPreviewForRowMatch(string path)
    {
        var issue = Check(Create(), path);
        Assert.Equal("RELATED_FIELD_PREVIEW_REQUIRED", issue.Code);
        Assert.False(issue.IsError);
    }

    /// <summary>显示Alias和宿主ReferenceName不属于运行导航名，保持待验证而不是擅自猜中。</summary>
    [Theory]
    [InlineData("客户显示名.Name")]
    [InlineData("StableHostReference.Name")]
    public void DoesNotGuessDisplayOrRegistrationAliases(string path) =>
        Assert.Equal("RELATED_FIELD_UNVERIFIED", Check(Create(), path).Code);

    /// <summary>禁用关系、父源/目标字段失效、键数不等和重叠关系均为具体提示，不升为确定行错误。</summary>
    [Theory]
    [InlineData("relation", "RELATED_RELATION_DISABLED")]
    [InlineData("source", "RELATED_SOURCE_UNAVAILABLE")]
    [InlineData("field", "RELATED_FIELD_NOT_FOUND")]
    [InlineData("disabledField", "RELATED_FIELD_DISABLED")]
    [InlineData("keys", "RELATED_KEY_INVALID")]
    [InlineData("ambiguous", "RELATED_RELATION_AMBIGUOUS")]
    public void MetadataFailuresRemainAdvisory(string change, string code)
    {
        var report = Create();
        switch (change)
        {
            case "relation": report.DataRelations[0].Enabled = false; break;
            case "source": report.DataSources[1].Enabled = false; break;
            case "field": report.DataSources[1].Fields.RemoveAt(1); break;
            case "disabledField": report.DataSources[1].Fields[1].Enabled = false; break;
            case "keys": report.DataRelations[0].ParentColumns = "Id,Second"; break;
            case "ambiguous": report.DataRelations.Add(new() { Name = "Another", ChildDataSourceName = "Orders", ParentDataSourceName = "Customers" }); break;
        }
        var issue = Check(report, "Customers.Name");
        Assert.Equal(code, issue.Code); Assert.False(issue.IsError);
    }

    /// <summary>当前源声明的完整点号键优先，哪怕同名关系禁用也不额外误报关系问题。</summary>
    [Fact]
    public void DirectDottedFieldWinsBeforeRelation()
    {
        var report = Create(); report.DataRelations[0].Enabled = false;
        report.DataSources[0].Fields.Add(new() { Name = "Customers.Name" });
        Assert.Empty(DesignerExpressionReferences.Check(report, "Orders", "[Fields.Customers.Name]"));
    }

    /// <summary>父行上的完整剩余点号键优先于继续拆关系；多级关系也能发现目标架构。</summary>
    [Fact]
    public void ParentDottedFieldAndMultiHopRespectRuntimeOrder()
    {
        var report = Create();
        Assert.Equal("RELATED_FIELD_PREVIEW_REQUIRED", Check(report, "Customers.Address.City").Code);
        report.DataSources.Add(new() { Name = "Regions", Fields = [new() { Name = "Id" }, new() { Name = "Title" }] });
        report.DataRelations.Add(new() { Name = "RegionLink", ChildDataSourceName = "Customers", ParentDataSourceName = "Regions", ParentColumns = "Id", ChildColumns = "RegionId" });
        Assert.Equal("RELATED_FIELD_PREVIEW_REQUIRED", Check(report, "Customers.RegionLink.Title").Code);
    }

    /// <summary>缺失架构/过长链只提示分析边界，不枚举对象补字段或读取父表。</summary>
    [Fact]
    public void UnknownSchemaAndDepthAreBounded()
    {
        var report = Create(); report.DataSources[1].Fields.Clear();
        Assert.Equal("RELATED_SCHEMA_UNAVAILABLE", Check(report, "Customers.Name").Code);
        Assert.Equal("RELATED_PATH_LIMIT", Check(Create(), string.Join('.', Enumerable.Repeat("Parent", 34))).Code);
    }

    /// <summary>正式临时JSON验证组件与分组键关系路径，问题能定位组头或文本，不依赖数据库。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualPreviewUsesRelatedValuesAndIssuesLocateCurrentObjects(bool grouped)
    {
        DesignerState state = new(); var sample = Create();
        state.Report.DataSources.Clear(); foreach (var source in sample.DataSources) { source.Kind = ReportDataSourceKind.Sql; source.Query = "不执行"; state.Report.DataSources.Add(source); }
        state.Report.DataRelations.Clear(); foreach (var relation in sample.DataRelations) state.Report.DataRelations.Add(relation);
        var page = state.Report.Pages[0]; page.Bands.Clear();
        TextObject text = new() { Name = "CustomerText", Width = 60, Height = 8, Expression = "[Fields.Customers.Name]" };
        ReportBand band = new() { Name = "Data1", Kind = ReportBandKind.Data, DataSourceName = "Orders", Height = 10, Components = [text] };
        page.Bands.Add(band);
        ReportBand header = new() { Name = "Group1", Kind = ReportBandKind.GroupHeader, GroupExpression = "[Fields.Customers.Name]", Height = 10,
            Components = [new TextObject { Width = 60, Height = 8, Text = "RELATED_GROUP" }] };
        if (grouped) page.Bands.Add(header);
        state.ValidateReport();
        var issue = state.ValidationIssues.First(item => item.Code == "EXPRESSION_RELATED_FIELD_PREVIEW_REQUIRED" && item.ObjectId == (grouped ? header.Id : text.Id));
        state.SelectReport(); state.SelectValidationIssue(issue);
        if (grouped) Assert.Same(header, state.SelectedBand); else Assert.Same(text, state.SelectedComponent);
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"Orders":[{"CustomerId":1},{"CustomerId":2}],"Customers":[{"Id":1,"Name":"SYNTHETIC_A"},{"Id":2,"Name":"SYNTHETIC_B"}]}}"""));
        string html = await state.PreviewHtmlAsync(); Assert.Null(state.ErrorMessage);
        Assert.Contains("SYNTHETIC_A", html); Assert.Contains("SYNTHETIC_B", html);
        if (grouped) Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "RELATED_GROUP").Count);
    }
}
