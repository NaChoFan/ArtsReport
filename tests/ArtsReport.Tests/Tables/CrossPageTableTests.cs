using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Tables;

/// <summary>
/// 包含表格跨页布局和渲染测试。
/// </summary>
public sealed class CrossPageTableTests
{
    /// <summary>跨页段必须继承非等宽列和组件边框，不能在重建布局内容时退化为平均列宽/默认边框。</summary>
    [Fact]
    public async Task TablePageFragmentsPreserveColumnWidthsAndBorders()
    {
        var report = CreateCrossPageTableReport();
        var source = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        source.Columns = [new() { Width = 20 }, new() { Width = 80 }];
        source.BorderLines = ReportBorderLines.Top | ReportBorderLines.Bottom;
        source.BorderColor = "#FF0000";
        source.BorderWidth = 2;
        foreach (var row in source.Rows) row.Cells.Add(new() { Text = "第二列" });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(component => component.Content is TableLayoutContent).ToArray();
        Assert.Equal(2, components.Length);
        Assert.All(components, component =>
        {
            Assert.Equal(new[] { 20d, 80d }, Assert.IsType<TableLayoutContent>(component.Content).ColumnWidths);
            Assert.Equal(source.BorderLines, component.BorderLines);
            Assert.Equal(source.BorderColor, component.BorderColor);
            Assert.Equal(source.BorderWidth, component.BorderWidth);
        });
    }

    /// <summary>
    /// 验证表格按完整行分页、续页重复表头，并避开页脚预留区域。
    /// </summary>
    [Fact]
    public async Task TableSplitsByWholeRowsAndRepeatsHeader()
    {
        ReportDocument report = CreateCrossPageTableReport();

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());

        Assert.Equal(2, layout.Pages.Count);
        List<TableLayoutContent> tables = layout.Pages
            .SelectMany(page => page.Bands)
            .SelectMany(band => band.Components)
            .Select(component => component.Content)
            .OfType<TableLayoutContent>()
            .ToList();
        Assert.Equal(2, tables.Count);
        Assert.Equal(["表头", "数据1", "数据2", "数据3"], tables[0].Rows.Select(GetFirstCellText));
        Assert.Equal(["表头", "数据4"], tables[1].Rows.Select(GetFirstCellText));

        foreach (ReportLayoutPage page in layout.Pages)
        {
            LayoutBand footer = Assert.Single(page.Bands.Where(band => band.Kind == ReportBandKind.PageFooter));
            LayoutBand tableBand = Assert.Single(page.Bands.Where(band => band.Kind == ReportBandKind.ReportTitle));
            Assert.True(tableBand.Bounds.Bottom <= footer.Bounds.Top);
        }
    }

    /// <summary>
    /// 验证分页切点不会落在 RowSpan 合并单元格覆盖的行之间。
    /// </summary>
    [Fact]
    public async Task TableKeepsRowSpanBlockOnSamePage()
    {
        ReportDocument report = CreateCrossPageTableReport();
        TableObject table = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        table.Height = 60;
        report.Pages[0].Bands[0].Height = 60;
        table.Rows =
        [
            CreateRow("表头", 10),
            CreateRow("普通行", 20),
            new TableRow
            {
                Height = 15,
                Cells = [new TableCell { Text = "跨两行", RowSpan = 2 }],
            },
            CreateRow("合并覆盖行", 15),
        ];

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        List<TableLayoutContent> tables = layout.Pages
            .SelectMany(page => page.Bands)
            .SelectMany(band => band.Components)
            .Select(component => component.Content)
            .OfType<TableLayoutContent>()
            .ToList();

        Assert.Equal(2, tables.Count);
        Assert.Equal(["表头", "普通行"], tables[0].Rows.Select(GetFirstCellText));
        Assert.Equal(["表头", "跨两行", "合并覆盖行"], tables[1].Rows.Select(GetFirstCellText));
        Assert.Equal(2, tables[1].Rows[1].Cells[0].RowSpan);
    }
    /// <summary>
    /// 验证多组件 Band 分页时，上方组件只出现在首段，下方组件只跟随末段。
    /// </summary>
    [Fact]
    public async Task TableBandKeepsLeadingAndTrailingComponentsOnCorrectParts()
    {
        ReportDocument report = CreateCrossPageTableReport();
        ReportBand band = report.Pages[0].Bands[0];
        TableObject table = Assert.IsType<TableObject>(band.Components[0]);
        table.Top = 10;
        band.Height = 87;
        band.Components.Insert(0, new TextObject
        {
            Name = "表格标题",
            Text = "仅首段标题",
            Top = 0,
            Width = 60,
            Height = 5,
        });
        band.Components.Add(new TextObject
        {
            Name = "表格说明",
            Text = "仅末段说明",
            Top = 82,
            Width = 60,
            Height = 5,
        });

        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());

        Assert.Equal(2, layout.Pages.Count);
        LayoutBand firstPart = Assert.Single(layout.Pages[0].Bands.Where(item => item.Kind == ReportBandKind.ReportTitle));
        LayoutBand lastPart = Assert.Single(layout.Pages[1].Bands.Where(item => item.Kind == ReportBandKind.ReportTitle));
        Assert.Contains(firstPart.Components, component => component.SourceName == "表格标题");
        Assert.DoesNotContain(firstPart.Components, component => component.SourceName == "表格说明");
        Assert.DoesNotContain(lastPart.Components, component => component.SourceName == "表格标题");
        LayoutComponent trailing = Assert.Single(lastPart.Components.Where(component => component.SourceName == "表格说明"));
        LayoutComponent lastTable = Assert.Single(lastPart.Components.Where(component => component.Content is TableLayoutContent));
        Assert.True(trailing.Bounds.Top >= lastTable.Bounds.Bottom);
        Assert.True(lastPart.Bounds.Bottom <= 60);

        RenderResult result = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);
        Assert.Equal(1, CountOccurrences(html, "仅首段标题"));
        Assert.Equal(1, CountOccurrences(html, "仅末段说明"));
    }
    /// <summary>
    /// 验证 HTML 输出包含每页表头，且每条数据只输出一次。
    /// </summary>
    [Fact]
    public async Task HtmlRendererOutputsRepeatedTableHeaderWithoutDuplicatingDataRows()
    {
        ReportLayoutDocument layout = await new ReportLayoutEngine().LayoutAsync(CreateCrossPageTableReport(), new ReportLayoutOptions());
        RenderResult result = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string html = Encoding.UTF8.GetString(result.Content);

        Assert.Equal(2, CountOccurrences(html, "表头"));
        for (int index = 1; index <= 4; index++)
        {
            Assert.Equal(1, CountOccurrences(html, $"数据{index}"));
        }
    }

    /// <summary>验证真实 FRX 超高表格在两种 DataBand 分栏方向中按栏段分页，并保持 RowSpan、重复表头和辅助组件归属。</summary>
    [Fact]
    public async Task FrxTallTableFlowsAcrossColumnsAndPagesWithoutSplittingMergedRows()
    {
        string samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-column-table.frx");
        Assert.True(File.Exists(samplePath), $"缺少 FRX 回归样本：{samplePath}");
        FrxReportTemplateSerializer serializer = new();
        await using FileStream input = File.OpenRead(samplePath);
        ReportDocument report = await serializer.ReadAsync(input, new ReportLoadOptions());
        ReportBand band = Assert.Single(Assert.Single(report.Pages).Bands);
        Assert.Equal(DataBandColumnLayout.DownThenAcross, band.ColumnLayout);
        TableObject table = Assert.IsType<TableObject>(band.Components.Single(item => item.Name == "LongTable"));
        Assert.Equal(11, table.Rows.Count);
        Assert.Equal(2, table.Rows[2].Cells[0].RowSpan);
        Assert.InRange(table.Height, 9.99, 10.01);

        ReportLayoutDocument down = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        Assert.Equal(2, down.Pages.Count);
        AssertTableSegments(down,
        [
            (0, 0d, new[] { "表头", "D1", "D2", "D3" }),
            (0, 50d, new[] { "表头", "D4", "D5", "D6", "D7" }),
            (1, 0d, new[] { "表头", "D8", "D9", "D10" }),
        ]);
        Assert.Equal(2, GetTableSegments(down)[0].Table.Rows[2].Cells[0].RowSpan);
        Assert.Equal(1, CountComponents(down, "TableTitle"));
        Assert.Equal(1, CountComponents(down, "TableNote"));
        Assert.Contains(down.Pages[0].Bands[0].Components, item => item.SourceName == "TableTitle");
        Assert.Contains(down.Pages[1].Bands[^1].Components, item => item.SourceName == "TableNote");

        band.ColumnLayout = DataBandColumnLayout.AcrossThenDown;
        ReportLayoutDocument across = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions());
        Assert.Equal(3, across.Pages.Count);
        AssertTableSegments(across,
        [
            (0, 0d, new[] { "表头", "D1", "D2", "D3" }),
            (1, 0d, new[] { "表头", "D4", "D5", "D6", "D7" }),
            (2, 0d, new[] { "表头", "D8", "D9", "D10" }),
        ]);
        Assert.Equal(1, CountComponents(across, "TableTitle"));
        Assert.Equal(1, CountComponents(across, "TableNote"));

        await using MemoryStream output = new();
        await serializer.WriteAsync(report, output, new ReportSaveOptions());
        output.Position = 0;
        ReportDocument roundTripped = await serializer.ReadAsync(output, new ReportLoadOptions());
        ReportBand writtenBand = Assert.Single(Assert.Single(roundTripped.Pages).Bands);
        Assert.Equal(DataBandColumnLayout.AcrossThenDown, writtenBand.ColumnLayout);
        Assert.Equal(11, Assert.IsType<TableObject>(writtenBand.Components.Single(item => item.Name == "LongTable")).Rows.Count);
    }

    private static ReportDocument CreateCrossPageTableReport()
    {
        TableObject table = new()
        {
            Name = "跨页表格",
            Width = 100,
            Height = 70,
            RepeatHeader = true,
            Rows =
            [
                CreateRow("表头", 10),
                CreateRow("数据1", 15),
                CreateRow("数据2", 15),
                CreateRow("数据3", 15),
                CreateRow("数据4", 15),
            ],
        };
        ReportPage page = new()
        {
            Settings = new PageSettings
            {
                Width = 120,
                Height = 75,
                LeftMargin = 5,
                RightMargin = 5,
                TopMargin = 5,
                BottomMargin = 5,
            },
            Bands =
            [
                new ReportBand
                {
                    Name = "表格区",
                    Kind = ReportBandKind.ReportTitle,
                    Height = 70,
                    Components = [table],
                },
                new ReportBand
                {
                    Name = "页脚",
                    Kind = ReportBandKind.PageFooter,
                    Height = 10,
                },
            ],
        };

        return new ReportDocument { Name = "跨页表格测试", Pages = [page] };
    }

    private static TableRow CreateRow(string text, double height)
    {
        return new TableRow
        {
            Height = height,
            Cells = [new TableCell { Text = text }],
        };
    }

    private static string GetFirstCellText(TableLayoutRow row)
    {
        return Assert.Single(row.Cells).Text;
    }

    /// <summary>按页面、栏位和行文本精确断言表格分页段。</summary>
    private static void AssertTableSegments(ReportLayoutDocument layout, IReadOnlyList<(int PageIndex, double Left, string[] Rows)> expected)
    {
        List<(int PageIndex, LayoutBand Band, TableLayoutContent Table)> actual = GetTableSegments(layout);
        Assert.Equal(expected.Count, actual.Count);
        for (int index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index].PageIndex, actual[index].PageIndex);
            Assert.InRange(actual[index].Band.Bounds.Left, expected[index].Left - .02, expected[index].Left + .02);
            Assert.Equal(expected[index].Rows, actual[index].Table.Rows.Select(GetFirstCellText).ToArray());
        }
    }

    /// <summary>按页面顺序提取所有只含一个表格组件的分页 Band 段。</summary>
    private static List<(int PageIndex, LayoutBand Band, TableLayoutContent Table)> GetTableSegments(ReportLayoutDocument layout)
    {
        List<(int PageIndex, LayoutBand Band, TableLayoutContent Table)> result = [];
        for (int pageIndex = 0; pageIndex < layout.Pages.Count; pageIndex++)
        {
            foreach (LayoutBand band in layout.Pages[pageIndex].Bands.Where(item => item.SourceName == "TableData"))
            {
                TableLayoutContent table = Assert.IsType<TableLayoutContent>(Assert.Single(band.Components.Where(item => item.Content is TableLayoutContent)).Content);
                result.Add((pageIndex, band, table));
            }
        }
        return result;
    }

    /// <summary>统计指定源名称的组件在全部分页段中出现次数。</summary>
    private static int CountComponents(ReportLayoutDocument layout, string sourceName) => layout.Pages
        .SelectMany(page => page.Bands)
        .SelectMany(band => band.Components)
        .Count(component => component.SourceName == sourceName);

    private static int CountOccurrences(string source, string value)
    {
        return source.Split(value, StringSplitOptions.None).Length - 1;
    }
}
