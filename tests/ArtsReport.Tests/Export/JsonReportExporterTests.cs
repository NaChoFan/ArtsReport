using System.Text;
using System.Text.Json;
using ArtsReport.Core;
using ArtsReport.Export.Common.Json;
using ArtsReport.Layout;
using ArtsReport.Layout.Output;
using ArtsReport.Rendering;

namespace ArtsReport.Tests.Export;

/// <summary>回读 UTF-8 JSON 数据，核对页面顺序、原值归属、嵌套过滤、诊断及导出取消。</summary>
public sealed class JsonReportExporterTests
{
    /// <summary>用正式布局生成两页数据，确保导出保留求值后的正文和页码，不保存表达式或重新求值。</summary>
    /// <returns>页面内容和文档标识均回读完成后结束的任务。</returns>
    [Fact]
    public async Task ExportsPreparedPagesWithoutReevaluatingExpressions()
    {
        var report = new ReportDocument();
        foreach (string name in new[] { "区域一", "区域二" })
        {
            report.Pages.Add(new ReportPage
            {
                Name = name,
                Bands =
                [
                    new ReportBand
                    {
                        Name = "报表头", Kind = ReportBandKind.ReportTitle, Height = 20,
                        Components = [new TextObject { Name = "项目", Expression = "宿主表达式", Width = 60, Height = 10 }],
                    },
                ],
            });
        }
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new ReportLayoutOptions
        {
            EvaluateExpression = (_, _) => $"数据{++calls}",
        });
        int preparedCalls = calls;
        var exporter = new JsonReportExporter();
        var result = await exporter.RenderAsync(new RenderContext
        {
            LayoutDocument = layout, Format = RenderFormat.Json, Title = "统计\"报表\"\n三月",
        });
        Assert.Equal(preparedCalls, calls);
        Assert.Equal(RenderFormat.Json, exporter.Format);
        Assert.Equal(RenderFormat.Json, result.Format);
        Assert.Equal("application/json; charset=utf-8", result.ContentType);
        Assert.Equal((byte)'{', result.Content[0]);
        using var doc = JsonDocument.Parse(result.Content);
        var root = doc.RootElement;
        Assert.Equal("ArtsReport.Data", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("统计\"报表\"\n三月", root.GetProperty("title").GetString());
        Assert.DoesNotContain("宿主表达式", Encoding.UTF8.GetString(result.Content));
        var pages = root.GetProperty("pages");
        Assert.Equal(2, pages.GetArrayLength());
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(i + 1, pages[i].GetProperty("pageNumber").GetInt32());
            Assert.Equal(layout.Pages[i].LogicalPageNumber, pages[i].GetProperty("logicalPageNumber").GetInt32());
            var band = pages[i].GetProperty("bands")[0];
            Assert.Equal("报表头", band.GetProperty("name").GetString());
            var text = Assert.IsType<TextLayoutContent>(layout.Pages[i].Bands[0].Components[0].Content);
            Assert.Equal(text.Text, band.GetProperty("components")[0].GetProperty("value").GetString());
        }
    }

    /// <summary>检查合并格后跟随的业务格不会被误删，保留文本、数字、日期、跨天时长和布尔边界。</summary>
    /// <returns>读取两行表格和复选框的类型值后结束的任务。</returns>
    [Fact]
    public async Task TableWritesAnchorsAndTypedCellsWithoutGuessingStrings()
    {
        TableLayoutContent table = new()
        {
            Rows =
            [
                new TableLayoutRow
                {
                    Cells =
                    [
                        new() { Text = "0007", NumericValue = 7, PreserveText = true, RowSpan = 2, ColumnSpan = 2 },
                        new() { Text = "￥12.50", NumericValue = 12.5 },
                        new() { Text = "三月", DateTimeValue = new DateTime(2026, 3, 1, 8, 9, 10, DateTimeKind.Utc) },
                    ],
                },
                new TableLayoutRow
                {
                    Cells =
                    [
                        new() { Text = "49:00", TimeSpanValue = TimeSpan.FromHours(49) },
                        new() { Text = "=1+2" },
                    ],
                },
            ],
        };
        using var doc = await RenderAsync(
            new LayoutComponent { ComponentKind = "TableObject", Content = table },
            new LayoutComponent { ComponentKind = "CheckBoxObject", Content = new CheckBoxLayoutContent { Text = "已付", IsChecked = true } });
        var components = Components(doc);
        var rows = components[0].GetProperty("rows");
        var first = rows[0].GetProperty("cells");
        Assert.Equal(3, first.GetArrayLength());
        Assert.Equal(2, first[0].GetProperty("columnSpan").GetInt32());
        Assert.Equal(2, first[0].GetProperty("rowSpan").GetInt32());
        Assert.Equal("0007", first[0].GetProperty("value").GetString());
        Assert.Equal("￥12.50", first[1].GetProperty("text").GetString());
        Assert.Equal(12.5, first[1].GetProperty("value").GetDouble());
        Assert.Equal("2026-03-01T08:09:10", first[2].GetProperty("value").GetString());
        var second = rows[1].GetProperty("cells");
        Assert.Equal("duration", second[0].GetProperty("valueType").GetString());
        Assert.Equal("2.01:00:00", second[0].GetProperty("value").GetString());
        Assert.Equal("=1+2", second[1].GetProperty("value").GetString());
        Assert.True(components[1].GetProperty("value").GetBoolean());
    }

    /// <summary>验证隐藏组件、禁止导出的嵌套子树、图片和模板地址都不会泄漏；预览用途仍保留可见内容。</summary>
    /// <returns>导出和预览分别检查完毕后结束的任务。</returns>
    [Fact]
    public async Task FiltersNestedSubreportsAndPreservesOnlyPlainRichText()
    {
        var child = new SubreportLayoutContent
        {
            TemplateReference = "private-template.frx",
            ExpandedComponents =
            [
                new() { Content = new RichTextLayoutContent { Content = "<b>A&amp;B</b>", IsHtml = true } },
                new() { Content = new RichTextLayoutContent { Content = @"{\rtf1\ansi Run}", IsRtf = true } },
                new() { Content = new TextLayoutContent { Text = "hidden" }, IsVisible = false },
                new() { Content = new TextLayoutContent { Text = "preview-only" }, Exportable = false },
            ],
        };
        var box = new LayoutComponent
        {
            Content = new ContainerLayoutContent
            {
                Components =
                [
                    new() { Content = child },
                    new() { Content = new PictureLayoutContent { Source = "https://private-image" } },
                    new() { Content = child, SourceName = "suppressed-parent", Exportable = false },
                ],
            },
        };
        using var doc = await RenderAsync(box);
        string json = doc.RootElement.GetRawText();
        foreach (string blocked in new[] { "private-template", "private-image", "hidden", "preview-only", "suppressed-parent" })
            Assert.DoesNotContain(blocked, json);
        var nested = Components(doc)[0].GetProperty("components");
        Assert.Equal(2, nested.GetArrayLength());
        Assert.Equal("visual", nested[1].GetProperty("valueType").GetString());
        var expanded = nested[0].GetProperty("components");
        Assert.Equal(2, expanded.GetArrayLength());
        Assert.Equal("A&B", expanded[0].GetProperty("value").GetString());
        Assert.Equal("Run", expanded[1].GetProperty("value").GetString());
        Assert.Equal(4, child.ExpandedComponents.Count);
        var context = CreateContext([box]);
        context.Purpose = RenderPurpose.Preview;
        string preview = Encoding.UTF8.GetString((await new JsonReportExporter().RenderAsync(context)).Content);
        Assert.Contains("preview-only", preview);
        Assert.DoesNotContain("hidden", preview);
    }

    /// <summary>检查多系列图表不会重复写首系列，非法数值、条码失败和未知内容有明确诊断。</summary>
    /// <returns>验证真实序列化字节可解析且诊断与所属节点对应的任务。</returns>
    [Fact]
    public async Task ChartSeriesAndDiagnosticValuesStayInTheirComponents()
    {
        var point = new ChartLayoutPoint { Category = "三月", Value = 12 };
        var chart = new ChartLayoutContent
        {
            Points = [point],
            Series =
            [
                new() { Name = "一", Points = [point] },
                new() { Name = "二", Kind = ChartKind.Line, Points = [new ChartLayoutPoint { Value = double.NaN }] },
            ],
        };
        using var doc = await RenderAsync(
            new LayoutComponent { Content = chart },
            new LayoutComponent { Content = new ChartLayoutContent { Points = [point] } },
            new LayoutComponent { Content = new BarcodeLayoutContent { Value = "021", DiagnosticMessage = "位数错误" } },
            new LayoutComponent { Content = new SubreportLayoutContent { DiagnosticMessage = "未加载" } },
            new LayoutComponent { Content = new object() });
        var components = Components(doc);
        var series = components[0].GetProperty("series");
        Assert.Equal(2, series.GetArrayLength());
        Assert.Equal("三月", series[0].GetProperty("points")[0].GetProperty("category").GetString());
        Assert.Equal("Line", series[1].GetProperty("kind").GetString());
        var invalid = series[1].GetProperty("points")[0];
        Assert.Equal(JsonValueKind.Null, invalid.GetProperty("value").ValueKind);
        Assert.Contains("有限数", invalid.GetProperty("diagnostic").GetString()!);
        Assert.Equal(12, components[1].GetProperty("series")[0].GetProperty("points")[0].GetProperty("value").GetInt32());
        Assert.Equal("021", components[2].GetProperty("value").GetString());
        Assert.Equal("位数错误", components[2].GetProperty("diagnostic").GetString());
        Assert.Equal("未加载", components[3].GetProperty("diagnostic").GetString());
        Assert.True(components[4].TryGetProperty("diagnostic", out _));
    }

    /// <summary>空报表保留空页面集合，预先取消必须终止而非生成空文件。</summary>
    /// <returns>分别检查空报表和取消行为的任务。</returns>
    [Fact]
    public async Task EmptyAndCanceledExportsAreDistinct()
    {
        var exporter = new JsonReportExporter();
        var context = new RenderContext { Format = RenderFormat.Json };
        using var doc = JsonDocument.Parse((await exporter.RenderAsync(context)).Content);
        Assert.Equal(0, doc.RootElement.GetProperty("pages").GetArrayLength());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.RenderAsync(context, new CancellationToken(true)));
    }

    /// <summary>将已求值组件放入一个物理页进行正式 JSON 导出。</summary>
    /// <param name="components">从第一项起按原顺序写入的布局组件。</param>
    /// <returns>调用者负责释放的解析结果。</returns>
    private static async Task<JsonDocument> RenderAsync(params LayoutComponent[] components)
        => JsonDocument.Parse((await new JsonReportExporter().RenderAsync(CreateContext(components))).Content);

    /// <summary>构建不需要数据访问的单页布局，供不同输出用途复用。</summary>
    /// <param name="components">实际导出时由布局层筛选的组件列表。</param>
    /// <returns>默认按文件导出筛选的渲染上下文。</returns>
    private static RenderContext CreateContext(LayoutComponent[] components) => new()
    {
        Format = RenderFormat.Json,
        LayoutDocument = new ReportLayoutDocument
        {
            Pages = [new ReportLayoutPage { PageNumber = 1, Bands = [new LayoutBand { Components = [.. components] }] }],
        },
    };

    /// <summary>读取固定单页测试数据的首个带，简化针对组件值的断言。</summary>
    /// <param name="document">调用者持有的已解析报表数据。</param>
    /// <returns>页面中首个带的组件数组。</returns>
    private static JsonElement Components(JsonDocument document)
        => document.RootElement.GetProperty("pages")[0].GetProperty("bands")[0].GetProperty("components");
}
