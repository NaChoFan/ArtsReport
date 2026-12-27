using System.Net;
using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.WebAssembly.State.Wizard;

namespace ArtsReport.Tests.Designer;

/// <summary>验证向导使用正式编辑状态、字段表达式、分组汇总及可逆的页面创建。</summary>
public sealed class ReportWizardTests
{
    /// <summary>横表按新列序和组键生成，真实数据排序后分别小计，撤销一次即可恢复空白模板。</summary>
    [Fact]
    public async Task GroupedTableUsesSelectedOrderAndResetsTotals()
    {
        var state = new DesignerState();
        var original = Assert.Single(state.Report.Pages);
        var source = Assert.Single(state.Report.DataSources);
        source.Source = """[{"Name":"B","Quantity":1,"Amount":7},{"Name":"A","Quantity":2,"Amount":13},{"Name":"A","Quantity":3,"Amount":5}]""";
        var draft = new ReportWizardModel(state.Report)
        {
            Title = "清单 [Fields.Name]", GroupBy = "Name", Sum = "Amount", Landscape = true, ReplaceBlank = true,
        };
        draft.Move("Amount", -1);
        Assert.Empty(state.ApplyWizard(draft));
        var page = Assert.Single(state.Report.Pages);
        Assert.True(page.Settings.Width > page.Settings.Height);
        var fields = page.Bands.Single(b => b.Kind == ReportBandKind.Data).Components.OfType<TextObject>();
        Assert.Equal(["[Data.Name]", "[Data.Amount]", "[Data.Quantity]"], fields.Select(t => t.Expression));
        var preview = WebUtility.HtmlDecode(await state.PreviewHtmlAsync());
        Assert.Null(state.ErrorMessage);
        Assert.Contains("清单 [Fields.Name]", preview);
        Assert.Contains("小计 18", preview);
        Assert.Contains("小计 7", preview);
        Assert.True(preview.IndexOf("小计 18", StringComparison.Ordinal) < preview.IndexOf("小计 7", StringComparison.Ordinal));
        await state.UndoAsync();
        Assert.Equal(original.Id, Assert.Single(state.Report.Pages).Id);
        Assert.Empty(state.Report.Totals);
    }

    /// <summary>字段禁用、移除及无效源都不能写入模板，也不应替换用户的已有内容。</summary>
    [Fact]
    public void RejectsStaleSelectionsAndPreservesExistingPage()
    {
        var state = new DesignerState();
        var source = Assert.Single(state.Report.DataSources);
        source.Fields = [new() { Name = "Price", DisplayName = "单价" }, new() { Name = "Hidden", Enabled = false }];
        var draft = new ReportWizardModel(state.Report) { Cards = true, Sum = "Price" };
        Assert.Equal("Price", Assert.Single(draft.Selected));
        source.Fields[0].Enabled = false;
        Assert.NotEmpty(state.ApplyWizard(draft));
        Assert.False(state.CanUndo);
        source.Fields[0].Enabled = true;
        state.AddText();
        draft.ReplaceBlank = true;
        Assert.NotEmpty(state.ApplyWizard(draft));
        var original = Assert.Single(state.Report.Pages);
        draft.ReplaceBlank = false;
        Assert.Empty(state.ApplyWizard(draft));
        Assert.Same(original, state.Report.Pages[0]);
        var card = state.Report.Pages[1].Bands.Single(b => b.Kind == ReportBandKind.Data);
        Assert.Equal("单价", Assert.IsType<TextObject>(card.Components[0]).Text);
        Assert.Equal("[Data.Price]", Assert.IsType<TextObject>(card.Components[1]).Expression);
        Assert.Contains(state.Report.Pages[1].Bands, b => b.Kind == ReportBandKind.ReportSummary);
        source.Enabled = false;
        Assert.NotEmpty(state.ApplyWizard(draft));
        Assert.Equal(2, state.Report.Pages.Count);
    }

    /// <summary>不拼接嵌套对象、重复键、表达式片段或文件路径，取消选中时同步移除引用。</summary>
    [Fact]
    public void OnlySimpleEmbeddedKeysAreEligible()
    {
        var state = new DesignerState();
        var source = Assert.Single(state.Report.DataSources);
        source.Source = """[{"地区":"闽","金额":12,"x]":1,"Obj":{},"List":[],"A":3},{"a":1}]""";
        var draft = new ReportWizardModel(state.Report) { GroupBy = "地区", Sum = "金额" };
        Assert.Equal(["地区", "金额", "A"], draft.Available);
        draft.Toggle("地区");
        draft.Toggle("金额");
        Assert.Empty(draft.GroupBy);
        Assert.Empty(draft.Sum);
        source.Source = "not-a-file.json";
        draft.Choose(source);
        Assert.Empty(draft.Available);
        Assert.NotEmpty(state.ApplyWizard(draft));
    }
}
