using System.Data;
using ArtsReport.Core;
using ArtsReport.Export.Common;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using SkiaSharp;

namespace ArtsReport.Tests.FrxLayout;

/// <summary>从旧模板和业务数据验证断打记录范围、纸面坐标、换页和整单缓存隔离。</summary>
public sealed class PrintContinuationTests
{
    private const string Template = """
        <Report DoublePass="true">
          <Dictionary>
            <TableDataSource Name="Items" Enabled="true"><Column Name="N" DataType="System.Int32"/></TableDataSource>
          </Dictionary>
          <ReportPage Name="P" PaperWidth="80" PaperHeight="70" TopMargin="5" BottomMargin="5">
            <ReportTitleBand Name="Title" Height="18.9"/>
            <PageHeaderBand Name="Header" Height="18.9"/>
            <OverlayBand Name="Back" Height="18.9"/>
            <DataBand Name="Rows" Height="37.8" DataSource="Items" Filter="[Items.N] &gt; 0">
              <Sort><Sort Expression="[Items.N]"/></Sort>
              <TextObject Name="Marker" Width="32" Height="30" Top="-10" Fill="#FF0000" Border.Lines="All"/>
              <TextObject Name="Value" Left="36" Width="120" Height="22" Text="[Items.N]"/>
            </DataBand>
          </ReportPage>
        </Report>
        """;

    /// <summary>先筛选排序再切分明细，旧纸无页头或背景，新纸恢复正常版面；两种定位得到相同结果。</summary>
    [Fact]
    public async Task ResumeAfterSortAndRestoreFreshSheet()
    {
        using var report = new Report();
        await LoadAsync(report);
        var original = await report.PrepareAsync();
        var selected = new PrintContinuation { SkipRows = 1, TopMillimeters = 10, StartRow = 5, RowHeightMillimeters = 10 };
        foreach (var request in new[] { selected, new PrintContinuation { SkipRows = 1, TopMillimeters = 50 } })
        {
            var layout = await report.PrepareContinuationAsync(request);
            Assert.Same(original, report.PreparedPages);
            Assert.Equal(2, layout.Pages.Count);
            var first = layout.Pages[0];
            Assert.Equal(50d, first.ContinuationTop);
            Assert.Equal(50d, Assert.Single(first.Bands).Bounds.Top);
            Assert.Null(layout.Pages[1].ContinuationTop);
            Assert.Contains(layout.Pages[1].Bands, b => b.SourceName == "Header");
            Assert.Contains(layout.Pages[1].Bands, b => b.SourceName == "Back");
            Assert.Equal(["2", "3", "4"], layout.Pages.SelectMany(p => p.Bands).Where(b => b.SourceName == "Rows")
                .Select(b => Assert.IsType<TextLayoutContent>(b.Components[1].Content).Text));
            var image = await new PngReportExporter().RenderAsync(new() { LayoutDocument = layout, Format = RenderFormat.Png });
            using var bitmap = SKBitmap.Decode(image.Content);
            int boundary = (int)Math.Ceiling(50 * 96 / 25.4);
            Assert.All(bitmap.Pixels.Take(boundary * bitmap.Width), pixel => Assert.Equal(SKColors.White, pixel));
            Assert.Contains(bitmap.Pixels.Skip(boundary * bitmap.Width).Take(bitmap.Width * 15), p => p.Red > 200 && p.Green < 50);
        }
        Assert.Equal(4, original.Pages.SelectMany(p => p.Bands).Count(b => b.SourceName == "Rows"));
    }

    /// <summary>定位无效、没有新行、首条放不下和取消均不会退回整单打印或清除已有缓存。</summary>
    [Fact]
    public async Task RejectUnsafeRequestsAndKeepFullPreview()
    {
        using var report = new Report();
        await LoadAsync(report);
        var original = await report.PrepareAsync();
        foreach (var invalid in new PrintContinuation[] { new() { SkipRows = -1 }, new() { StartRow = 0 },
            new() { StartRow = 2 }, new() { TopMillimeters = double.NaN }, new() { TopMillimeters = -1 },
            new() { StartRow = 3, RowHeightMillimeters = double.MaxValue } })
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => report.PrepareContinuationAsync(invalid));
        foreach (var invalid in new PrintContinuation[] { new() { SkipRows = 4 }, new() { TopMillimeters = 65 }, new() { TopMillimeters = 62 } })
            await Assert.ThrowsAsync<ReportLayoutException>(() => report.PrepareContinuationAsync(invalid));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => report.PrepareContinuationAsync(new(), new CancellationToken(true)));
        Assert.Same(original, report.PreparedPages);
    }

    /// <summary>多根带、多个设计页共用已印计数，双遍计算时按原请求重新计数，不生成空白纸。</summary>
    [Fact]
    public async Task SkipWholePagesAndBands()
    {
        using var report = new Report();
        await report.LoadFromStringAsync("""
            <Report DoublePass="true">
              <ReportPage Name="One"><DataBand Name="A" Height="18.9" RowCount="2"/></ReportPage>
              <ReportPage Name="Two"><DataBand Name="B" Height="18.9" RowCount="2"/><DataBand Name="C" Height="18.9" RowCount="3"/></ReportPage>
            </Report>
            """, "test.frx");
        var result = await report.PrepareContinuationAsync(new() { SkipRows = 5, TopMillimeters = 35 });
        var page = Assert.Single(result.Pages);
        Assert.Equal(["C", "C"], page.Bands.Select(b => b.SourceName));
        Assert.Equal(35d, page.Bands[0].Bounds.Top);
        Assert.Null(report.PreparedPages);
    }

    private static async Task LoadAsync(Report report)
    {
        await report.LoadFromStringAsync(Template, "test.frx");
        using var items = new DataTable("Items");
        items.Columns.Add("N", typeof(int));
        foreach (int n in new[] { 4, 1, -1, 3, 2 }) items.Rows.Add(n);
        report.RegisterData(items, "Items");
    }
}
