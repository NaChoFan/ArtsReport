using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>验证零高页眉页脚、分组边界和普通带之间的设计与保存校验边界。</summary>
public sealed class DesignerBandHeightTests
{
    /// <summary>省略高度的骨架带往返 FRX 后仍为零，子带归属、分隔线及隐藏页脚保持原样。</summary>
    [Fact]
    public async Task FrxStructuralBandsRoundTripWithoutHeightErrors()
    {
        const string template = """
            <Report><ReportPage Name="Page1">
              <PageHeaderBand Name="Header"><ChildBand Name="Detail" Height="18.9"/></PageHeaderBand>
              <GroupHeaderBand Name="Group" Condition="1">
                <DataBand Name="Rows" Height="18.9"/>
                <GroupFooterBand Name="Rule">
                  <LineObject Name="Divider" Top="0" Width="75.6" Height="0"/>
                </GroupFooterBand>
              </GroupHeaderBand>
              <PageFooterBand Name="Footer" Visible="false"/>
            </ReportPage></Report>
            """;
        string text = template;
        for (int pass = 0; pass < 2; pass++)
        {
            DesignerState state = new();
            await state.OpenTemplateAsync(text, "structure.frx");
            Assert.Null(state.ErrorMessage);
            state.ValidateReport();
            Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code is "BAND_HEIGHT_INVALID" or "COMPONENT_SIZE_INVALID");
            var bands = state.Report.Pages.Single().Bands.ToDictionary(band => band.Name);
            foreach (string name in new[] { "Header", "Group", "Rule", "Footer" }) Assert.Equal(0, bands[name].Height);
            Assert.Equal("Header", bands["Detail"].ParentBandName);
            Assert.False(bands["Footer"].Visible);
            Assert.IsType<LineObject>(Assert.Single(bands["Rule"].Components));
            text = await state.SaveTemplateAsync("structure.frx");
            Assert.Null(state.ErrorMessage);
            Assert.NotEmpty(text);
        }
    }

    /// <summary>属性面板允许四种结构带提交零，输入保留毫米精度且支持一次撤销。</summary>
    /// <param name="kind">仅组织页面或分组结构的带类型。</param>
    [Theory]
    [InlineData(ReportBandKind.PageHeader)]
    [InlineData(ReportBandKind.PageFooter)]
    [InlineData(ReportBandKind.GroupHeader)]
    [InlineData(ReportBandKind.GroupFooter)]
    public async Task HeightEditPreservesPrecisionAndUndo(ReportBandKind kind)
    {
        DesignerState state = new();
        var band = state.AddBand(kind)!;
        state.UpdateSelectedBandHeight(1.125);
        Assert.Equal(1.125, band.Height);
        state.UpdateSelectedBandHeight(0);
        Assert.Equal(0, band.Height);
        await state.UndoAsync();
        var restored = state.Report.Pages.Single().Bands.Single(item => item.Name == band.Name);
        Assert.Equal(1.125, restored.Height);
        state.PreviewBandHeight(restored, 0);
        Assert.Equal(0, restored.Height);
    }

    /// <summary>负数及非有限值从输入栏或模型传入时都必须拒绝，即使当前带为空。</summary>
    /// <param name="height">非法毫米值。</param>
    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void InvalidHeightCannotBeCommitted(double height)
    {
        DesignerState state = new();
        var band = state.AddBand(ReportBandKind.PageHeader)!;
        double original = band.Height;
        state.UpdateSelectedBandHeight(height);
        Assert.NotNull(state.ErrorMessage);
        Assert.Equal(original, band.Height);
        state.PreviewBandHeight(band, height);
        Assert.Equal(original, band.Height);
        band.Height = height;
        Assert.Contains(new ReportTemplateValidator().Validate(state.Report), issue => issue.Code == "BAND_HEIGHT_INVALID");
    }

    /// <summary>空数据带、普通子带、标题或带内容的结构带都不能借用零高规则。</summary>
    [Fact]
    public void ZeroHeightDoesNotHideContentOrBypassComponentChecks()
    {
        foreach (var kind in new[] { ReportBandKind.Data, ReportBandKind.Child, ReportBandKind.ReportTitle })
            Assert.NotNull(ReportTemplateValidator.GetBandHeightError(new() { Kind = kind }, 0));
        DesignerState state = new();
        var band = state.AddBand(ReportBandKind.GroupFooter)!;
        double original = band.Height;
        foreach (ReportComponent item in new ReportComponent[]
        {
            new TextObject { Text = "内容", Width = 20, Height = 4 },
            new LineObject { Width = 10, Height = 1 },
            new LineObject { Width = 10, Top = 1, Height = 0 },
            new LineObject { Width = 0, Height = 0 },
        })
        {
            band.Components.Clear();
            band.Components.Add(item);
            state.UpdateSelectedBandHeight(0);
            Assert.Equal(original, band.Height);
            Assert.NotNull(state.ErrorMessage);
        }
        band.Height = 0;
        var issues = new ReportTemplateValidator().Validate(state.Report);
        Assert.Contains(issues, issue => issue.Code == "BAND_HEIGHT_INVALID");
        Assert.Contains(issues, issue => issue.Code == "COMPONENT_SIZE_INVALID");
        band.Components.Clear();
        band.Components.Add(new TextObject { Width = 20, Height = 0, Text = "零高文本" });
        issues = new ReportTemplateValidator().Validate(state.Report);
        Assert.Contains(issues, issue => issue.Code == "BAND_HEIGHT_INVALID");
        Assert.Contains(issues, issue => issue.Code == "COMPONENT_SIZE_INVALID");
    }
}
