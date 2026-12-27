using System.Data;
using System.Text;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Integration;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Data;

/// <summary>原生关系引用身份、模板往返和重新绑定回归；纯内存，不连接HIS/数据库或打印。</summary>
public sealed class RelationReferenceRegistrationTests
{
    private const string Frx = """
        <Report><Dictionary>
          <TableDataSource Name="ParentInternal" ReferenceName="Clinic.Items" Enabled="true"><Column Name="Id" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/></TableDataSource>
          <TableDataSource Name="ChildInternal" ReferenceName="Clinic.Details" Enabled="true"><Column Name="ParentId" DataType="System.Int32"/><Column Name="Name" DataType="System.String"/></TableDataSource>
          <Relation Name="DisplayedRelation" ReferenceName="Clinic.ItemsDetails" ParentDataSource="ParentInternal" ChildDataSource="ChildInternal" ParentColumns="Id" ChildColumns="ParentId" Enabled="true"/>
        </Dictionary><ReportPage Name="Page1"><DataBand Name="Children" DataSource="ChildInternal" Height="37.7952755905512">
          <TextObject Name="ParentText" Width="377.952755905512" Height="30" Text="[ChildInternal.ParentInternal.Name]"/>
        </DataBand></ReportPage></Report>
        """;

    /// <summary>三格式保存/重开必须保留独立引用名，且不得把注册引用名写成关系显示名。</summary>
    [Theory]
    [InlineData("report.frx")]
    [InlineData("report.artsreport.json")]
    [InlineData("report.artsreport.xml")]
    public async Task ReferenceIdentityRoundTrips(string format)
    {
        using Report report = await Report.FromStringAsync(Frx);
        Assert.Equal("Clinic.ItemsDetails", Assert.Single(report.Document.DataRelations).ReferenceName);
        using Report reopened = await Report.FromStringAsync(await report.SaveToStringAsync(format), format);
        ReportDataRelation relation = Assert.Single(reopened.Document.DataRelations);
        Assert.Equal("Clinic.ItemsDetails", relation.ReferenceName);
        Assert.Equal("DisplayedRelation", relation.Name); Assert.True(relation.Enabled);
    }

    /// <summary>DataSet注册使用稳定引用名更新原模型，保持Name/Enabled和数据带对关系的引用。</summary>
    [Fact]
    public async Task DataSetRegistrationReusesImportedRelationAndNavigatesParent()
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation relation = Assert.Single(report.Document.DataRelations);
        using DataSet data = CreateData();
        report.RegisterData(data, "Clinic", true);
        Assert.Same(relation, Assert.Single(report.Document.DataRelations));
        Assert.Equal("DisplayedRelation", relation.Name); Assert.True(relation.Enabled);
        string html = Encoding.UTF8.GetString((await report.RenderAsync(RenderFormat.Html)).Content);
        Assert.Contains("真实父行", html);
    }

    /// <summary>单独注册同样遵守稳定引用名，不用其显示名另外新建关系。</summary>
    [Fact]
    public async Task ExplicitRelationRegistrationReusesReferenceIdentity()
    {
        using Report report = await Report.FromStringAsync(Frx);
        using DataSet data = CreateData();
        report.RegisterData(data.Tables[0], "Clinic.Items"); report.RegisterData(data.Tables[1], "Clinic.Details");
        ReportDataRelation relation = Assert.Single(report.Document.DataRelations);
        report.RegisterData(data.Relations[0], "Clinic.ItemsDetails");
        Assert.Same(relation, Assert.Single(report.Document.DataRelations));
        Assert.Equal("DisplayedRelation", relation.Name); Assert.True(relation.Enabled);
    }

    /// <summary>引用名精确匹配优先于同名但属于另一注册域的关系，不抢占其他域身份。</summary>
    [Fact]
    public async Task ReferenceMatchWinsOverUnrelatedName()
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation selected = Assert.Single(report.Document.DataRelations);
        ReportDataRelation unrelated = new() { Name = "Clinic.ItemsDetails", ReferenceName = "Other.Relation", ParentColumns = "OtherKey", Enabled = false };
        report.Document.DataRelations.Insert(0, unrelated);
        using DataSet data = CreateData(); report.RegisterData(data, "Clinic", true);
        Assert.Equal(2, report.Document.DataRelations.Count); Assert.Equal("Id", selected.ParentColumns);
        Assert.Equal("OtherKey", unrelated.ParentColumns); Assert.False(unrelated.Enabled); Assert.Equal("Other.Relation", unrelated.ReferenceName);
    }

    /// <summary>新引用名与其他域显示名碰撞时产生唯一内部名，但稳定引用名不能改写。</summary>
    [Fact]
    public async Task NewReferenceCannotStealAnotherDomain()
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation unrelated = Assert.Single(report.Document.DataRelations);
        unrelated.Name = "Clinic.ItemsDetails"; unrelated.ReferenceName = "Other.Relation";
        using DataSet data = CreateData(); report.RegisterData(data, "Clinic", true);
        ReportDataRelation added = Assert.Single(report.Document.DataRelations.Where(item => !ReferenceEquals(item, unrelated)));
        Assert.Equal("Clinic.ItemsDetails2", added.Name); Assert.Equal("Clinic.ItemsDetails", added.ReferenceName); Assert.False(added.Enabled);
        Assert.Equal("Other.Relation", unrelated.ReferenceName); Assert.True(unrelated.Enabled);
    }

    /// <summary>旧模板空引用名保留按Name绑定兼容，首次注册补引用名但不重置禁用状态。</summary>
    [Fact]
    public async Task LegacyNameBindingMigratesWithoutRenamingOrEnabling()
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation original = Assert.Single(report.Document.DataRelations);
        original.Name = "Clinic.ItemsDetails"; original.ReferenceName = ""; original.Enabled = false;
        using DataSet data = CreateData(); report.RegisterData(data, "Clinic", true);
        Assert.Same(original, Assert.Single(report.Document.DataRelations));
        Assert.Equal("Clinic.ItemsDetails", original.ReferenceName); Assert.False(original.Enabled);
    }

    /// <summary>引用名按既有数据源规则忽略大小写，重复引用或重复内部名必须在表/启用变更前拒绝。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AmbiguousIdentityRejectsWholeDataSetBeforeMutation(bool duplicateReference)
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation original = Assert.Single(report.Document.DataRelations);
        report.Document.DataRelations.Add(new() { Name = duplicateReference ? "OtherName" : original.Name,
            ReferenceName = duplicateReference ? "clinic.itemsdetails" : "Other.Reference" });
        foreach (ReportDataSource source in report.Document.DataSources) source.Enabled = false;
        int[] fieldsBefore = report.Document.DataSources.Select(source => source.Fields.Count).ToArray();
        using DataSet data = CreateData(); data.Tables[0].Columns.Add("MustNotAppear");
        Assert.Throws<ArgumentException>(() => report.RegisterData(data, "Clinic", true));
        Assert.All(report.Document.DataSources, source => Assert.False(source.Enabled));
        Assert.Equal(fieldsBefore, report.Document.DataSources.Select(source => source.Fields.Count).ToArray());
        Assert.Equal("Id", original.ParentColumns); Assert.Equal(2, report.Document.DataRelations.Count);
    }

    /// <summary>引用名大小写不影响显式关系重绑定，保存时规范为此次宿主提供的稳定名。</summary>
    [Fact]
    public async Task ExplicitReferenceMatchingIgnoresCase()
    {
        using Report report = await Report.FromStringAsync(Frx);
        ReportDataRelation original = Assert.Single(report.Document.DataRelations); original.ReferenceName = "clinic.itemsdetails";
        using DataSet data = CreateData();
        report.RegisterData(data.Tables[0], "Clinic.Items"); report.RegisterData(data.Tables[1], "Clinic.Details");
        report.RegisterData(data.Relations[0], "Clinic.ItemsDetails");
        Assert.Same(original, Assert.Single(report.Document.DataRelations)); Assert.Equal("Clinic.ItemsDetails", original.ReferenceName);
    }

    /// <summary>设计属性通过现有命令快照参与保存/撤销/重做，显示名称和引用名可以独立编辑。</summary>
    [Fact]
    public async Task DesignerReferenceEditParticipatesInUndoRedoAndSave()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Frx, "source.frx");
        ReportDataRelation relation = Assert.Single(state.Report.DataRelations);
        state.UpdateDataRelation(relation, item => { item.Name = "ChangedDisplay"; item.ReferenceName = "Changed.Reference"; });
        Assert.True(state.HasUnsavedChanges); await state.UndoAsync();
        Assert.Equal("DisplayedRelation", Assert.Single(state.Report.DataRelations).Name);
        Assert.Equal("Clinic.ItemsDetails", Assert.Single(state.Report.DataRelations).ReferenceName);
        await state.RedoAsync();
        Assert.Equal("Changed.Reference", Assert.Single(state.Report.DataRelations).ReferenceName);
        using Report reopened = await Report.FromStringAsync(await state.SaveTemplateAsync("saved.frx"));
        Assert.Equal("ChangedDisplay", Assert.Single(reopened.Document.DataRelations).Name);
        Assert.Equal("Changed.Reference", Assert.Single(reopened.Document.DataRelations).ReferenceName);
    }

    private static DataSet CreateData()
    {
        DataSet data = new();
        DataTable parent = new("Items"); parent.Columns.Add("Id", typeof(int)); parent.Columns.Add("Name"); parent.Rows.Add(1, "真实父行");
        DataTable child = new("Details"); child.Columns.Add("ParentId", typeof(int)); child.Columns.Add("Name"); child.Rows.Add(1, "真实子行");
        data.Tables.Add(parent); data.Tables.Add(child);
        data.Relations.Add(new DataRelation("ItemsDetails", parent.Columns["Id"]!, child.Columns["ParentId"]!, false));
        return data;
    }
}
