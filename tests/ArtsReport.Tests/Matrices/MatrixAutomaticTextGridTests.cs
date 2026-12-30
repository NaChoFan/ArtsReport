using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Matrices;

/// <summary>显式全自动文字原型的测量、横向分页及严格拒绝边界。</summary>
public sealed class MatrixAutomaticTextGridTests
{
    /// <summary>仅全自动、字号明确且无额外子节点的文字网格可使用自动测量导入。混合、事件和丢失尺寸均继续拒绝。</summary>
    /// <param name="variant">对完整网格的单一修改。</param>
    /// <returns>读取原生矩阵，核实自动角色及有损结构的定位诊断。</returns>
    [Theory]
    [InlineData("valid")]
    [InlineData("mixed")]
    [InlineData("event")]
    [InlineData("missing")]
    public async Task OnlyCompleteAutomaticRolesUseMeasuredGrid(string variant)
    {
        const string source = """
            <Report><ReportPage Name="P"><ReportTitleBand Name="Band" Height="80">
              <MatrixObject Name="Pivot" DataSource="Sales">
                <MatrixRows><Header Expression="[Sales.Name]" Totals="false"/></MatrixRows>
                <MatrixColumns><Header Expression="[Sales.Year]" Totals="false"/></MatrixColumns>
                <MatrixCells><Cell Expression="[Sales.Amount]"/></MatrixCells>
                <TableColumn Width="70" AutoSize="true"/><TableColumn Width="50" AutoSize="true"/>
                <TableRow Height="23" AutoSize="true"><TableCell Font="Arial, 9pt" Text="姓名"/><TableCell Font="Arial, 9pt"/></TableRow>
                <TableRow Height="22" AutoSize="true"><TableCell Font="Arial, 9pt"/><TableCell Font="Arial, 9pt"/></TableRow>
              </MatrixObject>
            </ReportTitleBand></ReportPage></Report>
            """;
        var xml = variant switch
        {
            "mixed" => source.Replace("Width=\"70\" AutoSize=\"true\"", "Width=\"70\""),
            "event" => source.Replace("Text=\"姓名\"", "Text=\"姓名\" BeforePrintEvent=\"ApplyStyle\""),
            "missing" => source.Replace("Height=\"22\"", ""),
            _ => source,
        };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var serializer = new FrxReportTemplateSerializer();
        var options = new ReportLoadOptions { RejectUnsupportedContent = true };
        if (variant != "valid")
        {
            await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => serializer.ReadAsync(input, options));
            return;
        }
        var report = await serializer.ReadAsync(input, options);
        var matrix = Assert.IsType<MatrixObject>(report.Pages[0].Bands[0].Components[0]);
        Assert.True(matrix.HorizontalPagination);
        Assert.True(matrix.ColumnSizes!.Detail.AutoSize);
        Assert.True(matrix.Appearance!.Detail.AutoSize);
    }

    /// <summary>跨列文字不能被末列宽度上限直接截断，只有全自动角色才允许在此前的列继续补足需要的宽度。</summary>
    [Fact]
    public void MergedTitleGrowsEarlierAutomaticColumnAfterLastHitsItsMaximum()
    {
        var table = new TableLayoutContent
        {
            MatrixColumnSizes = [new() { AutoSize = true }, new() { AutoSize = true, MaxWidth = 4 }],
            ColumnWidths = [12, 12],
            Rows = [new()
            {
                MatrixAppearance = new() { AutoSize = true },
                Cells = [new() { Text = "一二三四五六七八九十", FontSize = 12, ColumnSpan = 2, RowSpan = 1 }],
            }],
        };
        var component = new LayoutComponent { Bounds = new(0, 0, 24, 10) };
        MatrixAutoSizeResolver.Apply(table, component, new MatrixObject { AutoSize = true }, new());
        Assert.Equal(4, table.ColumnWidths[1], 6);
        Assert.True(table.ColumnWidths[0] > 10);
        Assert.Equal(table.ColumnWidths.Sum(), component.Bounds.Width, 6);
    }
}
