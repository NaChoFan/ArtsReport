using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>字段拖放应直接生成可通过名称和内容区边界校验的文本框。</summary>
public sealed class DesignerFieldPlacementTests
{
    /// <summary>删除前一个文本框后，保留的文本框及其他报表带不应再与新增字段同名。</summary>
    [Fact]
    public void NewFieldsAvoidNamesRemainingAfterDeletionAndInOtherBands()
    {
        var (state, band, source, field) = Create();
        state.AddDataFieldText(source, field);
        var first = Assert.IsType<TextObject>(state.SelectedComponent);
        state.AddDataFieldText(source, field);
        state.SelectComponent(first);
        state.DeleteSelectedComponent();
        Assert.Single(band.Components);
        state.BeginDataFieldDrag(source, field);
        state.DropDataField(band, 15, 15);
        var header = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.PageHeader);
        state.BeginDataFieldDrag(source, field);
        state.DropDataField(header, 0, 0);
        Assert.Equal(2, band.Components.Count);
        Assert.Single(header.Components);
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == "NAME_DUPLICATE");
    }

    /// <summary>容器中的字段遵守容器局部尺寸，即使顶层组件数保持不变也要逐个生成不同名称。</summary>
    [Fact]
    public void RepeatedContainerDropsRespectLocalBoundsAndGlobalNames()
    {
        var (state, band, source, field) = Create();
        ContainerObject container = new() { Name = "Card", Width = 40, Height = 30 };
        band.Components.Add(container);
        foreach (double top in new[] { 0d, 10d })
        {
            state.BeginDataFieldDrag(source, field);
            state.DropDataField(band, container, 15, top);
        }
        Assert.Equal(2, container.Components.Count);
        Assert.All(container.Components, text => Assert.Equal(25d, text.Width));
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code is "NAME_DUPLICATE" or "COMPONENT_OUT_OF_CONTAINER");
    }

    /// <summary>靠近纸张右边缘放置时保留落点，并用实际内容区的剩余宽度限制文本框。</summary>
    /// <param name="draw">是否拖绘自定义尺寸，覆盖放置后再次设置宽高的入口。</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldPlacementUsesPageWidthLessBothMargins(bool draw)
    {
        var (state, band, source, field) = Create();
        var settings = state.Report.Pages[0].Settings;
        settings.Width = 120;
        settings.LeftMargin = 8;
        settings.RightMargin = 12;
        state.BeginDataFieldDrag(source, field);
        if (draw) state.DrawPaletteItem(band, 62.5, 7.5, 60, 10);
        else state.DropDataField(band, 62.5, 7.5);
        var text = Assert.IsType<TextObject>(Assert.Single(band.Components));
        Assert.Equal(62.5, text.Left);
        Assert.Equal(37.5, text.Width);
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == "COMPONENT_OUT_OF_BOUNDS");
    }

    private static (DesignerState State, ReportBand Band, ReportDataSource Source, ReportDataField Field) Create()
    {
        DesignerState state = new();
        var source = Assert.Single(state.Report.DataSources);
        ReportDataField field = new() { Name = "Name" };
        source.Fields.Add(field);
        var band = state.Report.Pages[0].Bands.Single(item => item.Kind == ReportBandKind.Data);
        state.SelectBand(band);
        return (state, band, source, field);
    }
}
