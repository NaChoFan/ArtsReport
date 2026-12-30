using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Scripting;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Matrices;

/// <summary>验证矩阵无斜纹高光的白色覆盖层、原生导入边界和保存重开行为。</summary>
public sealed class MatrixGlassFillTests
{
    /// <summary>按自建两层行分组原型检查表头底色、半格高光、白色透明度与最终聚合值。</summary>
    /// <returns>严格加载、自有 FRX 往返和布局检查的任务。</returns>
    [Fact]
    public async Task WhiteHeaderKeepsGlassAfterRoundTrip()
    {
        var serializer = new FrxReportTemplateSerializer();
        using var source = CreateMatrix("false", "0.13", "White");
        var report = await serializer.ReadAsync(source, new() { RejectUnsupportedContent = true });
        using var buffer = new MemoryStream();
        await serializer.WriteAsync(report, buffer, new());
        buffer.Position = 0;
        var reopened = await serializer.ReadAsync(buffer, new() { RejectUnsupportedContent = true });
        var matrix = Assert.IsType<MatrixObject>(reopened.Pages[0].Bands[0].Components[0]);
        Assert.True(MatrixGlassFill.TryRead(matrix.Appearance!.Headers[0].Detail.Background, out string color, out double blend));
        Assert.Equal("#404040", color);
        Assert.Equal(.13, blend, 6);
        var context = new ReportExecutionContext();
        context.SetTable(new("Sales", new[]
        {
            new ReportDataRow(new Dictionary<string, object?> { ["City"] = "A", ["Shop"] = "B", ["Year"] = 2026, ["Amount"] = 9 }),
        }));
        var evaluator = new BasicReportExpressionEvaluator();
        var layout = await new ReportLayoutEngine().LayoutAsync(reopened, new()
        {
            ExecutionContext = context,
            EvaluateExpression = (expression, runtime) => evaluator.Evaluate(expression, new() { ExecutionContext = runtime }),
        });
        var objects = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        var layer = Assert.Single(objects, component => component.IsTableCellComponent);
        var table = Assert.Single(objects.Select(item => item.Content).OfType<TableLayoutContent>());
        Assert.Equal("#21FFFFFF", layer.Background);
        Assert.Equal(table.Rows[0].Height / 2, layer.Bounds.Height, 6);
        Assert.Equal("#404040", table.Rows[0].Cells[2].Background);
        Assert.Equal("9", table.Rows[1].Cells[2].Text);
    }

    /// <summary>斜纹、非白色文字与无效混合比例不能绕过严格原生模板检查。底色只接受六位 RGB。</summary>
    /// <param name="hatch">斜纹标志。</param>
    /// <param name="blend">混合比例。</param>
    /// <param name="foreground">表头前景色。</param>
    /// <returns>验证严格加载报错的任务。</returns>
    [Theory]
    [InlineData("true", "0.13", "White")]
    [InlineData("false", "1.5", "White")]
    [InlineData("false", "0.13", "Black")]
    public async Task UnsupportedGlassStillFailsStrictImport(string hatch, string blend, string foreground)
    {
        var serializer = new FrxReportTemplateSerializer();
        using var source = CreateMatrix(hatch, blend, foreground);
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(source, new() { RejectUnsupportedContent = true }));
        Assert.Throws<ArgumentException>(() => MatrixGlassFill.Create("#404040;background:url(x)", .13));
        Assert.False(MatrixGlassFill.TryRead(MatrixGlassFill.Create("#404040", .13) + ";color:red", out _, out _));
    }

    /// <summary>构造两层行分组、一个动态列和一个高光标题格，不复制商业模板。</summary>
    /// <param name="hatch">斜纹开关。</param>
    /// <param name="blend">覆盖比例。</param>
    /// <param name="foreground">文字颜色。</param>
    /// <returns>独立的 UTF-8 模板流。</returns>
    private static MemoryStream CreateMatrix(string hatch, string blend, string foreground)
        => new(Encoding.UTF8.GetBytes($"""
            <Report><ReportPage Name="Page"><ReportTitleBand Name="Header" Height="150">
            <MatrixObject Name="Grid" DataSource="Sales" AutoSize="false" Height="56.7" Width="170.1">
              <MatrixRows><Header Expression="[Sales.City]" Totals="false"/><Header Expression="[Sales.Shop]" Totals="false"/></MatrixRows>
              <MatrixColumns><Header Expression="[Sales.Year]" Totals="false"/></MatrixColumns>
              <MatrixCells><Cell Expression="[Sales.Amount]"/></MatrixCells>
              <TableColumn Width="56.7"/><TableColumn Width="56.7"/><TableColumn Width="56.7"/>
              <TableRow Height="37.8"><TableCell Text="城市"/><TableCell Text="店铺"/><TableCell Fill="Glass" Fill.Color="64,64,64" Fill.Blend="{blend}" Fill.Hatch="{hatch}" TextFill.Color="{foreground}"/></TableRow>
              <TableRow Height="18.9"><TableCell/><TableCell/><TableCell/></TableRow>
            </MatrixObject></ReportTitleBand></ReportPage></Report>
            """));
}
