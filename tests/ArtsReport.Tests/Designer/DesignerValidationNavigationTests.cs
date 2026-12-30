using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>通过实际模板校验验证页面、带和不同层级的字段都能定位到正确对象。</summary>
public sealed class DesignerValidationNavigationTests
{
    /// <summary>页面和带名称重复时使用稳定标识选择问题对象，不从显示路径猜测。</summary>
    [Fact]
    public void DuplicateNamesPageAndBandIssuesNavigateToTheCorrectPage()
    {
        DesignerState state = new();
        state.NewBlankReport();
        ReportPage first = state.Report.Pages[0];
        ReportBand other = new() { Name = first.Bands[0].Name, Height = 12, DataSourceName = "Missing" };
        ReportPage page = new() { Name = first.Name, Bands = [other] };
        page.Settings.Width = 0;
        state.Report.Pages.Add(page);
        state.ValidateReport();

        var pageIssue = Assert.Single(state.ValidationIssues, item => item.Code == "PAGE_SIZE_INVALID");
        Assert.Equal(page.Id, pageIssue.ObjectId);
        state.SelectValidationIssue(pageIssue);
        Assert.Same(page, state.SelectedPage);
        Assert.Null(state.SelectedBand);
        var bandIssue = Assert.Single(state.ValidationIssues, item => item.Code == "DATA_SOURCE_MISSING");
        Assert.Equal(other.Id, bandIssue.ObjectId);
        state.SelectPage(first);
        state.SelectValidationIssue(bandIssue);
        Assert.Same(page, state.SelectedPage);
        Assert.Same(other, state.SelectedBand);
        Assert.Contains("数据源", state.StatusMessage);

        var duplicate = Assert.Single(state.ValidationIssues, item => item.Code == "NAME_DUPLICATE" && item.ObjectId == first.Bands[0].Id);
        state.SelectValidationIssue(duplicate);
        Assert.Same(first.Bands[0], state.SelectedBand);
        Assert.Contains("名称", state.StatusMessage);
    }

    /// <summary>重叠的明细字段只发出可操作的警告。选择后定位上层文本，移动后清除旧定位。</summary>
    [Fact]
    public void CoincidentFieldBoxesWarnWithoutChangingTheTemplate()
    {
        DesignerState state = new();
        state.NewBlankReport();
        ReportBand band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        var first = Field("Name");
        var last = Field("Price");
        var card = new ContainerObject { Name = "Card", Width = 90, Height = 12, Components = [first, last] };
        band.Components.Add(card);
        state.Report.DataSources.Add(new ReportDataSource { Name = "Items", Fields = [new() { Name = "Name" }, new() { Name = "Price" }] });
        band.DataSourceName = "Items";
        state.ValidateReport();
        var warning = Assert.Single(state.ValidationIssues, item => item.Code == "FIELD_TEXT_OVERLAP");
        Assert.Equal(ReportValidationSeverity.Warning, warning.Severity);
        Assert.Equal(last.Id, warning.ObjectId);
        Assert.Contains(first.Name, warning.Message);
        Assert.Contains("Card", warning.Path);
        Assert.Equal(first.Left, last.Left);
        state.SelectValidationIssue(warning);
        Assert.Same(last, state.SelectedComponent);
        Assert.Contains("移动", state.StatusMessage);
        last.Left = 45;
        state.MarkChanged();
        Assert.DoesNotContain(warning, state.ValidationIssues);
        state.SelectReport();
        state.SelectValidationIssue(warning);
        Assert.Null(state.SelectedComponent);
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, item => item.Code == "FIELD_TEXT_OVERLAP");
    }

    /// <summary>背景、静态文字、条件字段、隐藏字段、不同容器和仅局部相交的明细不触发重叠提醒。</summary>
    [Fact]
    public void DecorationConditionalVisibilityAndSeparateContainersAreNotOverlaps()
    {
        var hidden = Field("Hidden");
        hidden.IsVisible = false;
        var conditional = Field("Conditional");
        conditional.VisibleExpression = "[Fields.Enabled]";
        var offset = Field("Offset");
        offset.Left = 0.5;
        var label = Field("Label");
        label.Expression = null;
        label.Text = "金额";
        var card = new ContainerObject { Name = "Card", Width = 90, Height = 12, Components = [Field("Child")] };
        ReportBand band = new()
        {
            Height = 16, Components = [new ShapeObject { Name = "Background", Width = 45, Height = 8 }, label, Field("Current"), hidden, conditional, offset, card],
        };
        ReportDocument report = new() { Pages = [new ReportPage { Bands = [band] }], DataSources = [new() { Name = "Items" }] };
        Assert.DoesNotContain(new ReportTemplateValidator().Validate(report), item => item.Code == "FIELD_TEXT_OVERLAP");
    }

    /// <summary>模拟字段拖入画布后生成的直接绑定文本。</summary>
    /// <param name="name">字段名，同时用来区分测试中的文本对象。</param>
    /// <returns>原点及尺寸一致的字段文本框。</returns>
    private static TextObject Field(string name) => new() { Name = name, Width = 45, Height = 8, Expression = $"[Items.{name}]" };
}
