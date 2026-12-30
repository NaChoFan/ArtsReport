using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Rendering;

/// <summary>核对跨页输入、合并文字的绘制顺序和独立复选框的可缩放外观。</summary>
public sealed class InteractivePageAppearanceTests
{
    /// <summary>超高表单即使没有声明可拆，也应在第一页使用剩余空间，并把尾部问题留给下一页。</summary>
    [Fact]
    public async Task OversizeFormKeepsOneFieldPerQuestion()
    {
        var (layout, _) = await RenderAsync("""
            <ReportTitleBand Name="Heading" Height="40"><TextObject Name="Title" Width="200" Height="30" Text="Form"/></ReportTitleBand>
            <DataBand Name="Form" Height="1400" RowCount="1" Fill.Color="WhiteSmoke">
              <TextObject Name="Question" Width="200" Height="25" Text="Answer"/>
              <TextObject Name="Answer" Top="960" Width="200" Height="120" Editable="true"/>
              <CheckBoxObject Name="Choice" Top="1180" Width="40" Height="40" Editable="true"/>
            </DataBand>
            """);
        Assert.Equal(2, layout.Pages.Count);
        var parts = layout.Pages.SelectMany(page => page.Bands).Where(band => band.SourceName == "Form").ToList();
        Assert.Equal(2, parts.Count);
        Assert.All(parts, part => Assert.Equal("#f5f5f5", part.Background));
        var answer = Assert.Single(parts[0].Components, item => item.Editable);
        Assert.Equal("Answer", answer.SourceName);
        Assert.InRange(answer.Bounds.Height, 5, 20);
        Assert.Equal("Choice", Assert.Single(parts[1].Components).SourceName);
    }

    /// <summary>首格跨三行，绘制时须在所有行的底色之上，避免隔行着色遮挡文字。</summary>
    [Fact]
    public async Task MergedLetterPaintsAboveAlternatingBands()
    {
        var (layout, html) = await RenderAsync("""
            <DataBand Name="Rows" Height="37.8" RowCount="3" Fill.Color="WhiteSmoke">
              <TextObject Name="Letter" Width="37.8" Height="37.8" Duplicates="Merge" Text="A" Fill.Color="Blue"/>
              <TextObject Name="Body" Left="38" Width="120" Height="37.8" Text="Item"/>
            </DataBand>
            """);
        var page = Assert.Single(layout.Pages);
        var merged = Assert.Single(page.Bands.SelectMany(b => b.Components), c => c.IsMergedDuplicate);
        Assert.Equal(30, merged.Bounds.Height, 2);
        Assert.Same(merged, page.EnumeratePaintOperations().Last().Component);
        Assert.Contains("z-index:1", html.Split("<body>").Last());
    }

    /// <summary>独立符号依照组件边界居中，不使用固定大小的字体方框。</summary>
    [Fact]
    public async Task StandaloneCheckBoxUsesScalablePathsForBothStates()
    {
        var (_, html) = await RenderAsync("""
            <ReportTitleBand Name="Marks" Height="100">
              <CheckBoxObject Name="Plus" Width="12" Height="12" CheckedSymbol="Plus"/>
              <CheckBoxObject Name="Minus" Left="20" Width="80" Height="80" Checked="false" UncheckedSymbol="Minus" CheckColor="DarkOrange"/>
            </ReportTitleBand>
            """);
        Assert.Contains("data-state=\"checked\" viewBox=\"0 0 100 100\"", html);
        Assert.Contains("data-state=\"unchecked\" viewBox=\"0 0 100 100\"", html);
        Assert.Equal(2, html.Split("stroke=\"currentColor\"").Length - 1);
        Assert.Contains("color:DarkOrange", html, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(ReportLayoutDocument Layout, string Html)> RenderAsync(string bands)
    {
        string xml = $"""<Report><ReportPage Name="Sheet">{bands}</ReportPage></Report>""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var report = await new FrxReportTemplateSerializer().ReadAsync(stream, new());
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var output = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        return (layout, Encoding.UTF8.GetString(output.Content));
    }
}
