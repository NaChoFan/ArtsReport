using ArtsReport.Core;
using ArtsReport.Designer.Abstractions;
using ArtsReport.Designer.WebAssembly.State;

namespace ArtsReport.Tests.Designer;

/// <summary>用合成页面核对旧模板伸入边距的打印坐标和设计器越界警告。</summary>
public sealed class DesignerPageMarginTests
{
    private const string BoundsCode = "COMPONENT_OUT_OF_BOUNDS";

    /// <summary>纸面内的上、右边距文字经 FRX 重开和宿主 JSON 传输后维持坐标，普通 JSON 仍严格校验正文范围。</summary>
    /// <returns>完成两次导入和两种设计模式校验的任务。</returns>
    [Fact]
    public async Task LegacyDesignerPreservesSixMarginLabelsAcrossRoundTrip()
    {
        string template = """
            <Report><ReportPage Name="Sheet" PaperWidth="100" PaperHeight="120" LeftMargin="7" RightMargin="13" TopMargin="6">
              <ColumnHeaderBand Name="Heading" Width="302.4" Height="37.8">
                <TextObject Name="A" Text="甲" Top="-7.56" Width="75.6" Height="18.9"/>
                <TextObject Name="B" Text="乙" Left="264.6" Top="-7.56" Width="56.7" Height="18.9"/>
                <TextObject Name="C" Text="丙" Left="283.5" Top="11.34" Width="37.8" Height="11.34"/>
                <TextObject Name="D" Text="丁" Left="264.6" Top="22.68" Width="75.6" Height="15.12"/>
              </ColumnHeaderBand>
              <DataBand Name="Rows" Width="302.4" Height="37.8">
                <TextObject Name="E" Text="戊" Left="283.5" Width="37.8" Height="18.9"/>
                <TextObject Name="F" Text="己" Left="264.6" Top="18.9" Width="75.6" Height="18.9"/>
              </DataBand>
            </ReportPage></Report>
            """;
        DesignerState state = new();
        for (int pass = 0; pass < 2; pass++)
        {
            await state.OpenTemplateAsync(template, "labels.frx");
            Assert.Null(state.ErrorMessage);
            state.ValidateReport();
            Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == BoundsCode);
            var items = state.Report.Pages.Single().Bands.SelectMany(band => band.Components).ToDictionary(item => item.Name);
            Assert.Equal(-2, items["B"].Top, 6);
            Assert.Equal(90, items["F"].Left + items["F"].Width, 6);
            Assert.Equal(6, new ReportTemplateValidator().Validate(state.Report).Count(issue => issue.Code == BoundsCode));
            template = await state.SaveTemplateAsync("other.frx");
            Assert.Null(state.ErrorMessage);
        }

        string json = await state.SaveJsonAsync();
        await state.OpenJsonAsync(json);
        state.ValidateReport();
        Assert.Equal(6, state.ValidationIssues.Count(issue => issue.Code == BoundsCode));
        state.SetHostPageNumbers(new());
        state.ValidateReport();
        Assert.DoesNotContain(state.ValidationIssues, issue => issue.Code == BoundsCode);
        Assert.Equal(json, await state.SaveJsonAsync());
    }

    /// <summary>只允许与正文有交集的矩形使用实际边距，物理纸外、整个落在边距内和向下跨带仍告警。</summary>
    /// <param name="left">相对正文左边界的起点。</param>
    /// <param name="top">相对页眉顶部的起点。</param>
    /// <param name="width">矩形毫米宽度。</param>
    /// <param name="height">矩形毫米高度。</param>
    /// <param name="warn">是否应报告越界。</param>
    [Theory]
    [InlineData(-7, -6, 8, 8, false)]
    [InlineData(-7.001, -6, 8, 8, true)]
    [InlineData(-7, -6.001, 8, 8, true)]
    [InlineData(-7, 0, 7, 5, true)]
    [InlineData(0, -6, 10, 6, true)]
    [InlineData(79, 0, 14, 5, false)]
    [InlineData(79, 0, 14.001, 5, true)]
    [InlineData(80, 0, 5, 5, true)]
    [InlineData(79, 7, 10, 5, true)]
    public void PhysicalEdgesAreIndependentOfTheContentArea(double left, double top, double width, double height, bool warn)
    {
        TextObject label = new() { Text = "示例", Left = left, Top = top, Width = width, Height = height };
        var report = CreateReport(label);
        var issues = new ReportTemplateValidator().Validate(report, useLegacyPageMargins: true);
        Assert.Equal(warn, issues.Any(issue => issue.Code == BoundsCode && issue.ObjectId == label.Id));
    }

    /// <summary>栏目上方已有页眉时不可向上侵占，反向线、容器子对象、重复数据行和镜像装订均保持约束。</summary>
    [Fact]
    public void NonLeadingBandsContainersAndMirroredPagesKeepTheirOwnLimits()
    {
        TextObject heading = new() { Name = "Heading", Text = "标题", Top = -1, Width = 10, Height = 3 };
        var report = CreateReport(heading);
        var page = report.Pages[0];
        page.Bands.Add(new() { Name = "Header", Kind = ReportBandKind.PageHeader, Height = 3 });
        TextObject row = new() { Name = "Value", Text = "值", Top = -1, Width = 10, Height = 3 };
        TextObject nested = new() { Name = "Nested", Text = "子项", Left = 8, Width = 4, Height = 3 };
        LineObject line = new() { Name = "Rule", Left = 5, Width = -6, Height = 0 };
        TextObject mirrored = new() { Name = "Mirrored", Text = "装订", Left = 78, Width = 12, Height = 3 };
        page.Bands.Add(new() { Name = "Rows", Kind = ReportBandKind.Data, Height = 10,
            Components = [row, line, mirrored, new ContainerObject { Name = "Box", Width = 10, Height = 6, Components = [nested] }] });
        page.Settings.MirrorMargins = true;
        var issues = new ReportTemplateValidator().Validate(report, useLegacyPageMargins: true);
        foreach (var item in new ReportComponent[] { heading, row, line, mirrored })
            Assert.Contains(issues, issue => issue.Code == BoundsCode && issue.ObjectId == item.Id);
        Assert.Contains(issues, issue => issue.Code == "COMPONENT_OUT_OF_CONTAINER" && issue.ObjectId == nested.Id);
    }

    /// <summary>建立不对称边距和单一栏头，正文宽度为八十毫米。</summary>
    /// <param name="label">直接附着在栏头上的文字。</param>
    /// <returns>不含真实模板、脚本和数据的测试模型。</returns>
    private static ReportDocument CreateReport(TextObject label) => new()
    {
        Pages = [new ReportPage
        {
            Settings = new() { Width = 100, Height = 120, LeftMargin = 7, RightMargin = 13, TopMargin = 6 },
            Bands = [new() { Name = "Columns", Kind = ReportBandKind.ColumnHeader, Height = 10, Components = [label] }],
        }],
    };
}
