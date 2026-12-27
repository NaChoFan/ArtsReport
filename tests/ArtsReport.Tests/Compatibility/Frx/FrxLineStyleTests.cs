using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Compatibility.Frx;

/// <summary>核对 FRX 直线的点线、实线和自定义节奏在准备前后的解释。</summary>
public sealed class FrxLineStyleTests
{
    /// <summary>点长和间隔分别等于线宽，不能转成固定磅数，也不能把同带的普通直线改成点线。</summary>
    [Fact]
    public async Task DottedLinesUseStrokeUnitsAndPreserveExplicitPatterns()
    {
        const string xml = """
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Title" Height="75.6">
              <LineObject Name="Dotted" Width="94.5" Border.Style="Dot" />
              <LineObject Name="Wide" Width="94.5" Top="18.9" Border.Style="Dot" Border.Width="2" />
              <LineObject Name="Solid" Width="94.5" Top="37.8" />
              <LineObject Name="Custom" Width="94.5" Top="56.7" Border.Style="Dot" DashPattern="4, 2" />
            </ReportTitleBand></ReportPage></Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml));
        FrxReportTemplateSerializer serializer = new();
        ReportDocument report = await serializer.ReadAsync(input, new());
        AssertStyles(report);

        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        AssertStyles(await serializer.ReadAsync(saved, new()));
    }

    /// <summary>检查单位换算后的笔画和准备器实际交付给绘制端的相对节奏。</summary>
    private static void AssertStyles(ReportDocument report)
    {
        var lines = Assert.Single(Assert.Single(report.Pages).Bands).Components
            .Select(component => ReportPrimitiveContentFactory.CreateLine(Assert.IsType<LineObject>(component)))
            .ToArray();
        Assert.Equal(.75, lines[0].StrokeWidth);
        Assert.Equal(new[] { 1d, 1d }, lines[0].DashPattern);
        Assert.Equal(1.5, lines[1].StrokeWidth);
        Assert.Equal(new[] { 1d, 1d }, lines[1].DashPattern);
        Assert.Equal(.75, lines[2].StrokeWidth);
        Assert.Empty(lines[2].DashPattern);
        Assert.Equal(new[] { 4d, 2d }, lines[3].DashPattern);
    }
}
