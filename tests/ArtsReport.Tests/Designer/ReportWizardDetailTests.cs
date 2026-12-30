using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.State.Wizard;

namespace ArtsReport.Tests.Designer;

/// <summary>主从向导只生成用户选择的已启用关系，页面与原有数据字典可独立撤销。</summary>
public sealed class ReportWizardDetailTests
{
    /// <summary>两张订单号相同的单据须按复合键过滤各自明细，表头随子表输出，整次生成仅产生一次撤销。</summary>
    /// <returns>真实预览、模板重开和撤销检查的任务。</returns>
    [Fact]
    public async Task DetailRowsFollowTheirMasterAndUndoWithWholePage()
    {
        var state = CreateOrders();
        var original = Assert.Single(state.Report.Pages).Id;
        var draft = new ReportWizardModel(state.Report) { ReplaceBlank = true };
        draft.DetailRelation = Assert.Single(draft.GetDetailRelations(state.Report));
        Assert.Empty(state.ApplyWizard(draft));
        var page = Assert.Single(state.Report.Pages);
        var master = page.Bands.Single(b => b.Kind == ReportBandKind.Data && b.DataSourceName == "Orders");
        var detail = page.Bands.Single(b => b.Kind == ReportBandKind.Data && b.DataSourceName == "Lines");
        Assert.NotEqual(master.Name, detail.Name);
        Assert.Equal(master.Name, detail.ParentBandName);
        Assert.Equal("OrderLines", detail.RelationName);
        var header = page.Bands.Single(b => b.Kind == ReportBandKind.DataHeader);
        Assert.Equal(detail.Name, header.ParentBandName);
        Assert.Equal("商品", Assert.IsType<TextObject>(Assert.Single(header.Components)).Text);
        Assert.Equal("[Lines.Product]", Assert.IsType<TextObject>(Assert.Single(detail.Components)).Expression);
        string saved = await state.SaveTemplateAsync("orders.artsreport.json");
        var reopened = new DesignerState();
        await reopened.OpenTemplateAsync(saved, "orders.artsreport.json");
        string html = WebUtility.HtmlDecode(await reopened.PreviewHtmlAsync());
        Assert.Null(reopened.ErrorMessage);
        Assert.DoesNotContain("OrphanLine", html);
        string[] expected = ["FirstMaster", "FirstLine", "SecondMaster", "SecondLine"];
        int last = -1;
        foreach (string text in expected)
        {
            int position = html.IndexOf(text, StringComparison.Ordinal);
            Assert.True(position > last, $"主从行次序错误或未输出 {text}");
            Assert.Equal(position, html.LastIndexOf(text, StringComparison.Ordinal));
            last = position;
        }
        await state.UndoAsync();
        Assert.Equal(original, Assert.Single(state.Report.Pages).Id);
        Assert.Single(state.Report.DataRelations);
        Assert.False(state.CanUndo);
    }

    /// <summary>过期选择不得回退为未绑定明细，也不能在已有页面留下半成品。</summary>
    /// <param name="change">本次修改的关系或数据源条件。</param>
    [Theory]
    [InlineData("disabled")]
    [InlineData("source")]
    [InlineData("removed")]
    [InlineData("keys")]
    [InlineData("fields")]
    [InlineData("duplicate")]
    public void InvalidDetailDoesNotCreatePage(string change)
    {
        var state = CreateOrders();
        var draft = new ReportWizardModel(state.Report);
        var relation = Assert.Single(draft.GetDetailRelations(state.Report));
        draft.DetailRelation = relation;
        var child = state.Report.DataSources[1];
        switch (change)
        {
            case "disabled": relation.Enabled = false; break;
            case "source": child.Enabled = false; break;
            case "removed": state.Report.DataRelations.Remove(relation); break;
            case "keys": relation.ChildColumns = "OrderId"; break;
            case "fields": child.Fields[0].Enabled = false; break;
            case "duplicate": state.Report.DataRelations.Add(new ReportDataRelation { Name = relation.Name }); break;
        }
        Assert.Empty(draft.GetDetailRelations(state.Report));
        Assert.NotEmpty(state.ApplyWizard(draft));
        Assert.Single(state.Report.Pages);
        Assert.False(state.CanUndo);
    }

    /// <summary>重复生成的带名互不覆盖，列数受限，切换主表时清除之前选择的关系。</summary>
    [Fact]
    public void DetailColumnsFitPageAndRepeatedWizardsUseDistinctNames()
    {
        var state = CreateOrders();
        for (int i = 0; i < 9; i++) state.Report.DataSources[1].Fields.Add(new() { Name = $"Column{i}" });
        var draft = new ReportWizardModel(state.Report);
        draft.DetailRelation = Assert.Single(draft.GetDetailRelations(state.Report));
        Assert.Empty(state.ApplyWizard(draft));
        Assert.Empty(state.ApplyWizard(draft));
        var names = state.Report.Pages.SelectMany(page => page.Bands).Select(band => band.Name).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var page = state.Report.Pages.Last();
        var detail = page.Bands.Single(b => b.RelationName == "OrderLines");
        Assert.Equal(6, detail.Components.Count);
        double edge = 0;
        foreach (var item in detail.Components)
        {
            Assert.True(item.Left >= edge - 0.001);
            edge = item.Left + item.Width;
        }
        Assert.True(edge <= page.Settings.Width - page.Settings.LeftMargin - page.Settings.RightMargin + 0.001);
        draft.Choose(state.Report.DataSources[1]);
        Assert.Null(draft.DetailRelation);
        Assert.Empty(draft.GetDetailRelations(state.Report));
    }

    /// <summary>构造两个主体相同订单号的合成数据，明细故意逆序并附加无关行。</summary>
    /// <returns>不含任何编辑历史的本地设计会话。</returns>
    private static DesignerState CreateOrders()
    {
        var state = new DesignerState();
        var orders = state.Report.DataSources[0];
        orders.Name = "Orders";
        state.Report.Pages[0].Bands.Single(band => band.Kind == ReportBandKind.Data).DataSourceName = orders.Name;
        orders.Fields = [new() { Name = "Tenant" }, new() { Name = "Id" }, new() { Name = "Customer" }];
        orders.Source = """[{"Tenant":"A","Id":1,"Customer":"FirstMaster"},{"Tenant":"B","Id":1,"Customer":"SecondMaster"}]""";
        state.Report.DataSources.Add(new ReportDataSource
        {
            Name = "Lines", Kind = ReportDataSourceKind.Json,
            Fields = [new() { Name = "Tenant" }, new() { Name = "OrderId" }, new() { Name = "Product", DisplayName = "商品" }],
            Source = """[{"Tenant":"B","OrderId":1,"Product":"SecondLine"},{"Tenant":"C","OrderId":1,"Product":"OrphanLine"},{"Tenant":"A","OrderId":1,"Product":"FirstLine"}]""",
        });
        state.Report.DataRelations.Add(new ReportDataRelation
        {
            Name = "OrderLines", ParentDataSourceName = "Orders", ChildDataSourceName = "Lines",
            ParentColumns = "Tenant,Id", ChildColumns = "Tenant,OrderId",
        });
        return state;
    }
}
