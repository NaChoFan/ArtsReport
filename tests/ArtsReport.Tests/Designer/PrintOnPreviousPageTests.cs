using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer;

/// <summary>在同张纸上衔接两份设计，覆盖页数限制、尾带预留和溢出换纸。</summary>
public sealed class PrintOnPreviousPageTests
{
    /// <summary>FRX 导入及 JSON 重开保留接续选项，同一张纸只收集一次原目录项。</summary>
    [Fact]
    public async Task ReopenedPagesCanShareASinglePhysicalSheet()
    {
        var state = new DesignerState();
        await state.OpenTemplateAsync("""
            <Report>
              <ReportPage Name="A"><DataBand Name="First" Height="37.8">
                <TextObject Name="Item" Width="94.5" Height="37.8" Text="第一条" OutlineExpression="&quot;A&quot;" />
              </DataBand></ReportPage>
              <ReportPage Name="B" PrintOnPreviousPage="true">
                <DataBand Name="Second" Height="37.8" />
                <PageFooterBand Name="Last" Height="18.9" />
              </ReportPage>
            </Report>
            """, "continuous.frx");
        Assert.Null(state.ErrorMessage);
        var editor = new DesignerState();
        await editor.OpenJsonAsync(await state.SaveJsonAsync());
        Assert.Null(editor.ErrorMessage);
        Assert.True(editor.Report.Pages[1].PrintOnPreviousPage);
        var saved = await editor.SaveTemplateAsync("continuous.frx");
        Assert.Contains("PrintOnPreviousPage=\"true\"", saved);
        var document = await new ReportLayoutEngine().LayoutAsync(editor.Report, new() { PageLimit = 1 });
        var sheet = Assert.Single(document.Pages);
        Assert.Equal(["First", "Second", "Last"], sheet.Bands.Select(b => b.SourceName));
        Assert.Equal(sheet.Bands[0].Bounds.Bottom, sheet.Bands[1].Bounds.Top);
        Assert.Single(document.Outlines);
    }

    /// <summary>前页封底或没有剩余空间时另起一页，同尺寸有余量时按上一带下沿排版。</summary>
    [Theory]
    [InlineData(20, false, false, 1)]
    [InlineData(265, false, false, 2)]
    [InlineData(20, true, false, 2)]
    [InlineData(20, false, true, 2)]
    public async Task RespectsCompletedFootersAndPageLimits(double height, bool footer, bool differentPaper, int count)
    {
        var first = new ReportPage { Bands = [new() { Name = "First", Kind = ReportBandKind.Data, Height = height }] };
        if (footer) first.Bands.Add(new() { Name = "Bottom", Kind = ReportBandKind.PageFooter, Height = 5 });
        var second = new ReportPage
        {
            Name = "Next", PrintOnPreviousPage = true,
            Bands = [new() { Name = "Second", Kind = ReportBandKind.Data, Height = 20 }],
        };
        if (differentPaper) second.Settings.Width += 10;
        var document = await new ReportLayoutEngine().LayoutAsync(new() { Pages = [first, second] }, new());
        Assert.Equal(count, document.Pages.Count);
        Assert.Equal("Second", document.Pages[^1].Bands[^1].SourceName);
        Assert.Equal(count, document.Pages[^1].PageNumber);
    }
}
