using System.Text;
using System.Xml.Linq;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Core;
using ArtsReport.Integration;
using ArtsReport.Layout;
using ArtsReport.Rendering;
using ArtsReport.Serialization;

namespace ArtsReport.Tests.Tables;

/// <summary>验证普通表格内嵌对象的严格导入、原位回写、按记录求值和跨页定位，使用独立的盘点样例。</summary>
public sealed class TableCellComponentTests
{
    /// <summary>三种模板重开后都要保留对象的原始父格、顺序、显示属性、脚本正文及事件名称，覆盖格只往返。</summary>
    /// <param name="format">作为中间保存步骤的模板格式。</param>
    [Theory]
    [InlineData(TemplateFormat.Frx)]
    [InlineData(TemplateFormat.Json)]
    [InlineData(TemplateFormat.Xml)]
    public async Task StrictRoundTripPreservesHierarchyAndInertBindings(TemplateFormat format)
    {
        var source = XDocument.Load(Sample());
        var report = await ReadSampleAsync();
        IReportTemplateSerializer serializer = format switch
        {
            TemplateFormat.Frx => new FrxReportTemplateSerializer(),
            TemplateFormat.Xml => new XmlReportTemplateSerializer(),
            _ => new JsonReportTemplateSerializer(),
        };
        using MemoryStream stream = new();
        await serializer.WriteAsync(report, stream, new());
        stream.Position = 0;
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        report = await serializer.ReadAsync(stream, options);
        Assert.Empty(options.Diagnostics);
        Assert.False(options.AllowScripts);
        Assert.Equal(source.Root!.Element("ScriptText")!.Value, report.ScriptCode);
        var table = Assert.IsType<TableObject>(Assert.Single(report.Pages[0].Bands[0].Components));
        var cell = table.Rows[1].Cells[0];
        Assert.Equal("Inspection", cell.Name);
        Assert.Equal(2, cell.ColumnSpan);
        Assert.Equal(new[] { "Inspected", "Caption" }, cell.Components.Select(item => item.Name));
        var check = Assert.IsType<CheckBoxObject>(cell.Components[0]);
        Assert.False(check.IsChecked);
        Assert.Equal(CheckBoxUncheckedSymbol.Minus, check.UncheckedSymbol);
        Assert.Equal(ReportBorderLines.All, check.BorderLines);
        Assert.Equal(2, check.Left, 6);
        Assert.Equal(3, check.Top, 6);
        Assert.Equal(5, check.Width, 6);
        var label = Assert.IsType<TextObject>(cell.Components[1]);
        Assert.Equal("待盘点", label.Text);
        Assert.True(label.Bold);
        Assert.Equal(TextVerticalAlignment.Center, label.VerticalAlignment);
        var hidden = table.Rows[1].CoveredCells.Single(item => item.Cell.Name == "CoveredLabel");
        Assert.Equal("Archived", Assert.Single(hidden.Cell.Components).Name);

        using MemoryStream saved = new();
        await new FrxReportTemplateSerializer().WriteAsync(report, saved, new());
        saved.Position = 0;
        var frx = XDocument.Load(saved);
        foreach (var original in source.Descendants().Where(node => node.Parent?.Name == "TableCell"))
        {
            var written = frx.Descendants(original.Name).Single(node => (string?)node.Attribute("Name") == (string?)original.Attribute("Name"));
            Assert.Equal((string?)original.Parent!.Attribute("Name"), (string?)written.Parent!.Attribute("Name"));
            foreach (var attribute in original.Attributes().Where(attribute => attribute.Name.LocalName.EndsWith("Event", StringComparison.Ordinal)))
                Assert.Equal(attribute.Value, (string?)written.Attribute(attribute.Name));
        }
    }

    /// <summary>子组件从实际合并格原点定位，不受留白或覆盖格干扰；保留父格文字并按声明顺序绘制。</summary>
    [Fact]
    public async Task MergedCellUsesLogicalColumnAndRendersAboveItsText()
    {
        var report = await ReadSampleAsync();
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (expression, _) => throw new InvalidOperationException(expression),
        });
        var items = Assert.Single(Assert.Single(layout.Pages).Bands).Components;
        Assert.Equal(new[] { "Inventory", "Inspected", "Caption" }, items.Select(item => item.SourceName));
        var table = Assert.IsType<TableLayoutContent>(items[0].Content);
        Assert.Equal("*", table.Rows[1].Cells[0].Text);
        Assert.Equal(items[0].Bounds.Left + 12, items[1].Bounds.Left, 6);
        Assert.Equal(items[0].Bounds.Top + 11, items[1].Bounds.Top, 6);
        Assert.Equal(items[0].Bounds.Left + 18, items[2].Bounds.Left, 6);
        Assert.Equal(items[0].Bounds.Top + 10, items[2].Bounds.Top, 6);
        Assert.False(Assert.IsType<CheckBoxLayoutContent>(items[1].Content).IsChecked);
        var html = await new HtmlReportRenderer().RenderAsync(new RenderContext { LayoutDocument = layout });
        string markup = System.Net.WebUtility.HtmlDecode(Encoding.UTF8.GetString(html.Content));
        Assert.Contains("待盘点", markup);
        Assert.Contains("⊟", markup);
        Assert.DoesNotContain("NeverEvaluate", markup);
        Assert.DoesNotContain("OnInspect", markup);
    }

    /// <summary>宿主只登记数据，未授权业务脚本。原生字段绑定在保存重开后仍分别读取两行的状态和标签。</summary>
    [Fact]
    public async Task NativeDataBandBindingsSurviveStrictHostReloadWithoutScriptPermission()
    {
        string template = """
            <Report>
              <ScriptText>private void MustNotRun() { throw new System.InvalidOperationException(); }</ScriptText>
              <Dictionary><TableDataSource Name="Items" ReferenceName="Items" Enabled="true">
                <Column Name="Checked" DataType="System.Boolean"/><Column Name="Label" DataType="System.String"/>
              </TableDataSource></Dictionary>
              <ReportPage Name="Page"><DataBand Name="Rows" DataSource="Items" Height="37.8">
                <TableObject Name="Orders" Width="151.2" Height="37.8">
                  <TableRow Height="37.8"><TableCell Name="Status">
                    <CheckBoxObject Name="Flag" DataColumn="Items.Checked" Width="18.9" Height="18.9" AfterDataEvent="MustNotRun"/>
                    <TextObject Name="Value" Left="22.68" Width="113.4" Height="37.8" Text="[Items.Label]"/>
                  </TableCell></TableRow>
                </TableObject>
              </DataBand></ReportPage>
            </Report>
            """;
        for (int pass = 0; pass < 2; pass++)
        {
            using Report host = new();
            ReportLoadOptions options = new() { RejectUnsupportedContent = true };
            await host.LoadContentAsync(template, "inventory.frx", options);
            Assert.Empty(options.Diagnostics);
            host.RegisterJsonData("Items", """[{"Checked":false,"Label":"pending"},{"Checked":true,"Label":"done"}]""");
            var layout = await host.PrepareAsync();
            Assert.False(host.AllowScriptExecution);
            var children = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
                .Where(item => item.IsTableCellComponent).ToArray();
            Assert.Equal(new[] { false, true }, children.Select(child => child.Content).OfType<CheckBoxLayoutContent>().Select(check => check.IsChecked));
            Assert.Equal(new[] { "pending", "done" }, children.Select(child => child.Content).OfType<TextLayoutContent>().Select(label => label.Text));
            template = await host.SaveContentAsync("inventory.frx");
            Assert.Contains("AfterDataEvent=\"MustNotRun\"", template);
            Assert.Contains("[Items.Label]", template);
        }
    }

    /// <summary>子组件求值异常同时通知所属格并原样上抛，不能用空白内容代替错误。</summary>
    [Fact]
    public async Task ChildFailureKeepsOwningCellAndOriginalException()
    {
        var report = await ReadSampleAsync();
        var table = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        var cell = table.Rows[1].Cells[0];
        Assert.IsType<CheckBoxObject>(cell.Components[0]).Expression = "Invalid";
        var failure = new InvalidOperationException("无效字段");
        TableCell? observed = null;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => throw failure,
            TableCellFailure = (_, owner, _) => observed = owner,
        }));
        Assert.Same(failure, error);
        Assert.Same(cell, observed);
    }

    /// <summary>不允许将分格文字作为普通文本降级，模型、布局与三个模板写出入口都须明确拒绝。</summary>
    [Fact]
    public async Task UnsupportedModelCannotBeSavedAsPlainText()
    {
        var report = await ReadSampleAsync();
        var table = Assert.IsType<TableObject>(report.Pages[0].Bands[0].Components[0]);
        table.Rows[1].Cells[0].Components.Add(new CellularTextObject());
        await Assert.ThrowsAsync<ReportLayoutException>(() => new ReportLayoutEngine().LayoutAsync(report, new()));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().WriteAsync(report, Stream.Null, new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new XmlReportTemplateSerializer().WriteAsync(report, Stream.Null, new()));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => new JsonReportTemplateSerializer().WriteAsync(report, Stream.Null, new()));
    }

    /// <summary>横纵合并格以对象起点选择片段，两个方向的分页均须重定位，页数上限保留已准备的子项。</summary>
    /// <param name="order">横向和纵向面板的先后顺序。</param>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)]
    [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task SpanningCellPlacesEachChildOnExactlyOnePanel(ReportTablePageOrder order)
    {
        TableCell cell = new()
        {
            ColumnSpan = 2, RowSpan = 4,
            Components =
            [
                new TextObject { Name = "First", Left = 3, Top = 2, Text = "A" },
                new TextObject { Name = "Right", Left = 50, Top = 4, Text = "B" },
                new CheckBoxObject { Name = "Below", Left = 5, Top = 20, Width = 4, Height = 4 },
                new TextObject { Name = "Last", Left = 56, Top = 23, Text = "D" },
            ],
        };
        TableObject table = new()
        {
            Width = 100, Height = 40, CanBreak = true, HorizontalPagination = true, HeaderRowCount = 0, PageOrder = order,
            Columns = [new() { Width = 50 }, new() { Width = 50 }],
            Rows = [new() { Height = 10, Cells = [cell] }, new() { Height = 10 }, new() { Height = 10, PageBreak = true }, new() { Height = 10 }],
        };
        ReportPage page = new()
        {
            Settings = new() { Width = 50, Height = 100, LeftMargin = 0, RightMargin = 0, TopMargin = 0, BottomMargin = 0 },
            Bands = [new() { Kind = ReportBandKind.Data, Height = 40, Components = [table] }],
        };
        ReportDocument report = new() { Pages = [page] };
        ReportLayoutEngine engine = new();
        var layout = await engine.LayoutAsync(report, new());
        Assert.Equal(4, layout.Pages.Count);
        var children = layout.Pages.Select(panel => Assert.Single(panel.Bands.SelectMany(band => band.Components),
            item => item.IsTableCellComponent)).ToArray();
        Assert.Equal(order == ReportTablePageOrder.AcrossThenDown
            ? new[] { "First", "Right", "Below", "Last" } : new[] { "First", "Below", "Right", "Last" },
            children.Select(child => child.SourceName));
        Assert.Equal(0, children.Single(child => child.SourceName == "Right").Bounds.Left, 6);
        Assert.Equal(0, children.Single(child => child.SourceName == "Below").Bounds.Top, 6);
        Assert.Equal(6, children[3].Bounds.Left, 6);
        Assert.Equal(3, children[3].Bounds.Top, 6);
        var limited = await engine.LayoutAsync(report, new() { PageLimit = 1 });
        Assert.Equal("First", Assert.Single(Assert.Single(limited.Pages).Bands.SelectMany(band => band.Components),
            item => item.IsTableCellComponent).SourceName);
        Assert.Equal(56, cell.Components[3].Left);
        Assert.Equal(23, cell.Components[3].Top);
    }

    /// <summary>内嵌表达式与当前数据行同步，导出和打印条件继承表格并保留对象自身的限制。</summary>
    [Fact]
    public async Task ChildrenUseCurrentRowAndInheritTableRestrictions()
    {
        TableCell cell = new()
        {
            Components =
            [
                new CheckBoxObject { Name = "Flag", Expression = "Enabled", HideIfUnchecked = true, Printable = false },
                new TextObject { Name = "Code", Expression = "Label", PrintableExpression = "Enabled" },
            ],
        };
        TableObject table = new() { Name = "Grid", Width = 40, Height = 10, Exportable = false,
            Rows = [new() { Height = 10, Cells = [cell] }] };
        ReportDocument report = new() { Pages = [new() { Bands = [
            new() { Kind = ReportBandKind.Data, DataSourceName = "Rows", Height = 10, Components = [table] }] }] };
        ReportDataRow first = new(), second = new();
        ReportLayoutOptions options = new()
        {
            EvaluateExpression = (expression, context) => expression == "Enabled"
                ? context.CurrentRow == first : context.CurrentRow == first ? "alpha" : "beta",
        };
        options.ExecutionContext.SetTable(new ReportDataTable("Rows", [first, second]));
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var children = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)
            .Where(item => item.IsTableCellComponent).ToArray();
        Assert.Equal(4, children.Length);
        Assert.All(children, child => Assert.False(child.Exportable));
        Assert.True(children[0].IsVisible);
        Assert.False(children[0].Printable);
        Assert.True(children[1].Printable);
        Assert.False(children[2].IsVisible);
        Assert.False(children[3].Printable);
        Assert.Equal("alpha", Assert.IsType<TextLayoutContent>(children[1].Content).Text);
        Assert.Equal("beta", Assert.IsType<TextLayoutContent>(children[3].Content).Text);
    }

    /// <summary>嵌套表格按容器局部坐标绘制。自动列宽和行高必须容纳可见子项；隐藏的父表不能泄漏内容。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContainerRetainsLocalCoordinatesAndAutoSize(bool visible)
    {
        TableCell cell = new() { Components = [new TextObject { Name = "Inner", Left = 4, Top = 3, Width = 29, Height = 15, Text = "内容" }] };
        TableObject table = new()
        {
            Left = 5, Top = 6, Width = 10, Height = 8, IsVisible = visible, Printable = false,
            Columns = [new() { AutoSize = true, Width = 10 }], Rows = [new() { Height = 8, AutoSize = true, Cells = [cell] }],
        };
        ContainerObject container = new() { Left = 15, Top = 10, Width = 75, Height = 40, Components = [table] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Height = 50, Components = [container] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var contents = Assert.Single(layout.Pages[0].Bands[0].Components).GetChildren();
        Assert.Equal(2, contents.Count);
        Assert.Equal(33, contents[0].Bounds.Width, 6);
        Assert.Equal(18, contents[0].Bounds.Height, 6);
        Assert.Equal(9, contents[1].Bounds.Left, 6);
        Assert.Equal(9, contents[1].Bounds.Top, 6);
        Assert.Equal(visible, contents[1].IsVisible);
        Assert.False(contents[1].Printable);
    }

    /// <summary>自动列宽和行高确定后，子项仍以完整的合并区域计算右下锚点和剩余停靠区域。</summary>
    [Fact]
    public async Task CellAnchoringUsesFinalMergedSize()
    {
        TableCell cell = new()
        {
            ColumnSpan = 2,
            Components =
            [
                new CheckBoxObject { Name = "Corner", Left = 17, Top = 7, Width = 3, Height = 3,
                    Anchor = ReportAnchorStyles.Right | ReportAnchorStyles.Bottom },
                new TextObject { Name = "Left", Dock = ReportDockStyle.Left, Width = 5 },
                new TextObject { Name = "Fill", Dock = ReportDockStyle.Fill },
            ],
        };
        TableObject table = new()
        {
            Width = 20, Height = 10, Columns = [new() { Width = 10 }, new() { Width = 10, MinWidth = 20 }],
            Rows = [new() { Height = 10, MinHeight = 15, Cells = [cell] }],
        };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Height = 20, Components = [table] }] }] };
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new());
        var items = layout.Pages[0].Bands[0].Components;
        var grid = items[0].Bounds;
        Assert.Equal(new LayoutRectangle(grid.Left + 27, grid.Top + 12, 3, 3), items[1].Bounds);
        Assert.Equal(new LayoutRectangle(grid.Left, grid.Top, 5, 15), items[2].Bounds);
        Assert.Equal(new LayoutRectangle(grid.Left + 5, grid.Top, 25, 15), items[3].Bounds);
    }

    /// <summary>格内条码共享普通条码编码与坐标路径。每条明细独立编码，固定值和显示开关在模板往返后保持。</summary>
    /// <param name="format">设计器历史或文件使用的保存格式。</param>
    [Theory]
    [InlineData(TemplateFormat.Frx)]
    [InlineData(TemplateFormat.Json)]
    [InlineData(TemplateFormat.Xml)]
    public async Task CellBarcodesEncodePerRecordAndKeepRelativeBounds(TemplateFormat format)
    {
        const string source = """
            <Report><Dictionary><TableDataSource Name="Items" Enabled="true"><Column Name="Code" DataType="System.String"/></TableDataSource></Dictionary>
              <ReportPage><DataBand Name="Rows" DataSource="Items" Height="94.5">
                <TableObject Name="Grid" Width="453.6" Height="94.5">
                  <TableColumn Width="226.8"/><TableColumn Width="226.8"/>
                  <TableRow Height="94.5">
                    <TableCell><BarcodeObject Name="Product" Left="7.56" Top="3.78" Width="151.2" Height="75.6" DataColumn="Items.Code" Barcode="EAN13"/></TableCell>
                    <TableCell><TextObject Name="Caption" Text="批号" Width="151.2" Height="18.9"/>
                      <BarcodeObject Name="Lot" Left="11.34" Top="18.9" Width="151.2" Height="75.6" Text="123456" ShowText="false" Barcode="Pharmacode"/></TableCell>
                  </TableRow>
                </TableObject>
              </DataBand></ReportPage>
            </Report>
            """;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        IReportTemplateSerializer serializer = format switch
        {
            TemplateFormat.Frx => new FrxReportTemplateSerializer(),
            TemplateFormat.Xml => new XmlReportTemplateSerializer(),
            _ => new JsonReportTemplateSerializer(),
        };
        using MemoryStream saved = new();
        await serializer.WriteAsync(report, saved, new());
        saved.Position = 0;
        report = await serializer.ReadAsync(saved, new() { RejectUnsupportedContent = true });
        string[] codes = ["4006381333931", "5901234123457"];
        ReportLayoutOptions options = new() { EvaluateExpression = (_, context) => context.CurrentRow?.Get("Code") };
        options.ExecutionContext.SetTable(new ReportDataTable("Items", codes.Select(code =>
            new ReportDataRow(new Dictionary<string, object?> { ["Code"] = code }))));
        var layout = await new ReportLayoutEngine().LayoutAsync(report, options);
        var bands = Assert.Single(layout.Pages).Bands;
        Assert.Equal(2, bands.Count);
        for (int i = 0; i < bands.Count; i++)
        {
            var items = bands[i].Components;
            Assert.Equal(new[] { "Grid", "Product", "Caption", "Lot" }, items.Select(item => item.SourceName));
            var product = Assert.IsType<BarcodeLayoutContent>(items[1].Content);
            Assert.Equal(BarcodeKind.Ean13, product.Kind);
            Assert.Equal(codes[i], product.Value);
            Assert.NotEmpty(product.Modules);
            Assert.Equal(items[0].Bounds.Left + 2, items[1].Bounds.Left, 6);
            var lot = Assert.IsType<BarcodeLayoutContent>(items[3].Content);
            Assert.Equal(BarcodeKind.Pharmacode, lot.Kind);
            Assert.False(lot.ShowText);
            Assert.NotEmpty(lot.Modules);
            Assert.Equal(items[0].Bounds.Left + 63, items[3].Bounds.Left, 6);
            Assert.Equal(items[0].Bounds.Top + 5, items[3].Bounds.Top, 6);
        }
    }

    /// <summary>未知子类型、深层子项和无法往返的事件绑定继续按原有损内容策略报告。</summary>
    /// <param name="child">放入普通表格的未支持片段。</param>
    [Theory]
    [InlineData("<PictureObject Name='Unmapped'/>")]
    [InlineData("<TextObject><ShapeObject Name='Unmapped'/></TextObject>")]
    [InlineData("<CheckBoxObject Name='Unmapped' CustomEvent='Handler'/>")]
    public async Task UnsupportedCellContentStillFailsStrictLoading(string child)
    {
        string source = $"<Report><ReportPage><ReportTitleBand><TableObject><TableRow><TableCell Name='Target'>{child}</TableCell></TableRow></TableObject></ReportTitleBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() =>
            new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
        Assert.Contains("FRX_TABLE_CELL_CONTENT_UNSUPPORTED", error.Message);
        Assert.Contains("Unmapped", error.Message);
        Assert.Contains("Target", error.Message);
    }

    /// <summary>返回测试项目复制的独立盘点模板路径。</summary>
    private static string Sample() => Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-table-cell-objects.frx");

    /// <summary>以默认脚本权限和严格内容策略载入完整样例，任何降级诊断均使测试失败。</summary>
    /// <returns>含带事件复选框、标签及被覆盖文本的模板模型。</returns>
    private static async Task<ReportDocument> ReadSampleAsync()
    {
        using var input = File.OpenRead(Sample());
        ReportLoadOptions options = new() { RejectUnsupportedContent = true };
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Empty(options.Diagnostics);
        return report;
    }
}
