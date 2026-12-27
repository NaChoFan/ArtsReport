using ArtsReport.Tests.Export.Excel;
using ArtsReport.Tests.Export.Word;
using System.Text;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;
using ArtsReport.Core;
using ArtsReport.Serialization;
using ArtsReport.Export.Excel;
using ArtsReport.Export.Word;
using ArtsReport.Rendering;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.Abstractions;
using System.Xml.Linq;
using System.IO.Compression;

namespace ArtsReport.Tests.Tables;

/// <summary>宽Table必须按原生页序切片，并重复固定列；不能仅把FixedColumns导入成无效元数据。</summary>
public sealed class TableHorizontalPaginationTests
{
    /// <summary>原生缺省AcrossThenDown为先右后下，20个正文表达式各求值一次。</summary>
    [Fact]
    public async Task NativeDefaultOrderIsAcrossThenDown()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source()));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => { calls++; return value.Trim('[', ']'); } });
        Assert.Equal(20, calls); Assert.Equal(4, layout.Pages.Count);
        var tables = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => (TableLayoutContent)component.Content!).ToArray();
        Assert.Equal(new[] { "R1C2", "R1C4", "R3C2", "R3C4" }, tables.Select(table => table.Rows[1].Cells[1].Text));
        Assert.All(tables, table => { Assert.Equal(1, table.HeaderColumnCount); Assert.Equal(3, table.ColumnWidths.Count); Assert.Equal(3, table.Rows.Count); Assert.Equal(ReportTablePageOrder.AcrossThenDown, table.HorizontalPageOrder); });
        Assert.All(tables, table =>
        {
            Assert.False(table.HorizontalPagination);
            Assert.Empty(table.ColumnPagination);
        });
        // 同一横向面板的两个纵向分片只能共享计算结果，输出列宽仍是独立的可变快照。
        Assert.NotSame(tables[0].ColumnWidths, tables[2].ColumnWidths);
    }

    /// <summary>显式先下后右不能误用原生缺省页序；横纵同时分页时验证四页顺序。</summary>
    [Fact]
    public async Task DownThenAcrossOrderIsNotInterchanged()
    {
        var report = await Read(); Table(report).PageOrder = ReportTablePageOrder.DownThenAcross;
        var layout = await Layout(report);
        Assert.Equal(new[] { "R1C2", "R3C2", "R1C4", "R3C4" }, Tables(layout).Select(table => table.Rows[1].Cells[1].Text));
    }

    /// <summary>三格式保留页序/开关/固定列声明；声明大于列数只在运行时钳制。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsPreserveHorizontalIntent(int format)
    {
        var report = await Read(); var table = Table(report); table.HeaderColumnCount = 99; table.PageOrder = ReportTablePageOrder.DownThenAcross;
        IReportTemplateSerializer serializer = format switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        var reopened = Table(await serializer.ReadAsync(stream, new()));
        Assert.Equal(99, reopened.HeaderColumnCount); Assert.True(reopened.HorizontalPagination); Assert.Equal(ReportTablePageOrder.DownThenAcross, reopened.PageOrder);
    }

    /// <summary>关闭横向分页保持旧整表模型，开关可以在FRX产品标记中往返，不强制启用。</summary>
    [Fact]
    public async Task ExplicitOffIsNotReenabledByNativeDefaults()
    {
        var report = await Read(); Table(report).HorizontalPagination = false;
        using MemoryStream stream = new(); var serializer = new FrxReportTemplateSerializer(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        report = await serializer.ReadAsync(stream, new()); Assert.False(Table(report).HorizontalPagination);
        var layout = await Layout(report); Assert.Equal(2, layout.Pages.Count); Assert.All(Tables(layout), table => Assert.Equal(5, table.ColumnWidths.Count));
    }

    /// <summary>表头重复总开关关闭时，固定列不在右侧片段重复，但原生声明仍保留。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task DisabledRepeatDoesNotDuplicateFixedColumns(ReportTablePageOrder order)
    {
        var report = await Read(); var source = Table(report); source.RepeatHeader = false; source.PageOrder = order;
        var tables = Tables(await Layout(report)); Assert.Equal(4, tables.Length); Assert.All(tables, table => Assert.Equal(0, table.HeaderColumnCount));
        Assert.Equal(1, source.HeaderColumnCount); Assert.Equal(20, tables.SelectMany(table => table.Rows).SelectMany(row => row.Cells).Count(cell => cell.Text.StartsWith('R')));
    }

    /// <summary>Left仅占首个横向面板，后续面板可用整页，不能把空白左移量重复扣掉。</summary>
    [Fact]
    public async Task ContinuationPanelsUseFullWidthAndResetLeft()
    {
        var report = await Read(); Table(report).Left = 20; var layout = await Layout(report); Assert.Equal(6, layout.Pages.Count);
        var components = layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).ToArray();
        Assert.Equal(new[] { 20d, 0, 0, 20, 0, 0 }, components.Select(component => component.Bounds.Left));
        Assert.Equal(new[] { 40d, 60, 40, 40, 60, 40 }, components.Select(component => Math.Round(component.Bounds.Width, 6)));
    }

    /// <summary>页脚预留让每页只能放一个明细，页序仍先右后下且正文总量不变。</summary>
    [Fact]
    public async Task FooterReservationKeepsAllPanelsInsidePage()
    {
        var report = await Read(); report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageFooter, Height = 5 });
        var layout = await Layout(report); Assert.Equal(8, layout.Pages.Count);
        foreach (var component in layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components)) Assert.True(component.Bounds.Bottom <= 17.000001);
        Assert.All(Tables(layout), table => Assert.Equal(2, table.Rows.Count));
    }

    /// <summary>页眉页脚的页码在生成时就是最终顺序，不能先生成先下后右再交换页对象。</summary>
    [Fact]
    public async Task PageBoundExpressionsObserveFinalPageOrder()
    {
        var report = await Read(); report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageHeader, Height = 3,
            Components = [new TextObject { Name = "Counter", Width = 10, Height = 2, Expression = "Page" }] });
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, context) => value == "Page" ? context.CurrentPageNumber : value.Trim('[', ']') });
        Assert.Equal(8, layout.Pages.Count);
        for (int index = 0; index < layout.Pages.Count; index++)
        {
            var counter = layout.Pages[index].Bands.SelectMany(band => band.Components).Single(component => component.SourceName == "Counter");
            Assert.Equal((index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), ((TextLayoutContent)counter.Content!).Text);
        }
    }

    /// <summary>标题跨多个面板时，页眉与栏头按物理页各求值一次，首张被页数上限截断也要完整。</summary>
    /// <param name="titleFirst">首页是否先输出标题。</param>
    /// <param name="pageLimit">本次布局最大物理页数。</param>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 8)]
    [InlineData(false, 8)]
    public async Task SpanningTitleWritesBothHeadersOncePerPage(bool titleFirst, int pageLimit)
    {
        ReportDocument report = await Read();
        ReportPage page = report.Pages[0];
        page.TitleBeforeHeader = titleFirst;
        foreach (ReportBandKind kind in new[] { ReportBandKind.PageHeader, ReportBandKind.ColumnHeader })
            page.Bands.Add(new ReportBand
            {
                Kind = kind, Name = kind.ToString(), Height = 2,
                Components = [new TextObject { Name = $"{kind}Counter", Width = 10, Height = 2, Expression = "Page" }],
            });

        List<int> pageNumbers = [];
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new()
        {
            PageLimit = pageLimit,
            EvaluateExpression = (value, context) =>
            {
                if (value != "Page") return value.Trim('[', ']');
                pageNumbers.Add(context.CurrentPageNumber);
                return context.CurrentPageNumber;
            },
        });
        Assert.Equal(pageLimit, layout.Pages.Count);
        Assert.Equal(Enumerable.Range(1, pageLimit).SelectMany(number => new[] { number, number }), pageNumbers);
        for (int index = 0; index < layout.Pages.Count; index++)
        {
            var bands = layout.Pages[index].Bands;
            var header = Assert.Single(bands, band => band.Kind == ReportBandKind.PageHeader);
            var column = Assert.Single(bands, band => band.Kind == ReportBandKind.ColumnHeader);
            var title = Assert.Single(bands, band => band.Kind == ReportBandKind.ReportTitle);
            Assert.Equal(header.Bounds.Bottom, column.Bounds.Top, 6);
            if (titleFirst && index == 0) Assert.Equal(title.Bounds.Bottom, header.Bounds.Top, 6);
            else Assert.Equal(column.Bounds.Bottom, title.Bounds.Top, 6);
        }
    }

    /// <summary>跨页复用静态值但不共享可变单边参数；修改一个输出片段不能改其他片段或模板。</summary>
    [Fact]
    public async Task PanelSideOverridesAreIndependentSnapshots()
    {
        var report = await Read(); var source = Table(report).Rows[0].Cells[0]; source.BorderSides = new() { Left = new() { Width = 2 } };
        var tables = Tables(await Layout(report)); tables[0].Rows[0].Cells[0].BorderSides!.Left!.Width = 99;
        Assert.Equal(2, tables[1].Rows[0].Cells[0].BorderSides!.Left!.Width); Assert.Equal(2, source.BorderSides.Left.Width);
    }

    /// <summary>HTML与两种Office包都消费已物化的四页片段，不在导出端另行切列。</summary>
    [Fact]
    public async Task AllOutputPackagesUseTheSameFourPanels()
    {
        var layout = await Layout(await Read());
        var html = await new HtmlReportRenderer().RenderAsync(new() { LayoutDocument = layout });
        Assert.Equal(4, System.Text.RegularExpressions.Regex.Matches(Encoding.UTF8.GetString(html.Content), "<table").Count);
        var docx = await new DocxReportExporter().RenderAsync(new() { LayoutDocument = layout }); DocxExportTests.AssertValid(docx.Content);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using (ZipArchive zip = new(new MemoryStream(docx.Content))) { using var part = zip.GetEntry("word/document.xml")!.Open(); Assert.Equal(4, XDocument.Load(part).Descendants(w + "tbl").Count()); }
        var xlsx = await new XlsxReportExporter().RenderAsync(new() { LayoutDocument = layout }); XlsxSchemaValidationTests.AssertValid(xlsx.Content);
        using ZipArchive workbook = new(new MemoryStream(xlsx.Content)); Assert.Equal(4, workbook.Entries.Count(entry => entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)));
    }

    /// <summary>固定列块或单个后续列在新页也放不下必须报错，不能无限换页/压缩列宽。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task OversizedColumnsAreExplicitFailures(bool fixedBlock)
    {
        var report = await Read(); var table = Table(report); table.Columns[fixedBlock ? 0 : 1].Width = 80; table.Width = table.Columns.Sum(column => column.Width);
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>Wrapped保留声明并诊断，宽度即使较小也不能静默按其他模式运行。</summary>
    [Fact]
    public async Task WrappedIsPreservedButNotFalselyExecuted()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source().Replace("Name=\"WideTable\"", "Name=\"WideTable\" Layout=\"Wrapped\"", StringComparison.Ordinal)));
        ReportLoadOptions options = new(); var report = await new FrxReportTemplateSerializer().ReadAsync(input, options);
        Assert.Equal(ReportTablePageOrder.Wrapped, Table(report).PageOrder); Assert.Contains(options.Diagnostics, diagnostic => diagnostic.Code == "FRX_TABLE_WRAPPED_UNSUPPORTED");
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>状态接口校验并以单次事务保存开关/计数/顺序，撤销重做无字段丢失。</summary>
    [Fact]
    public async Task DesignerHorizontalSettingsHaveAtomicUndo()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableHorizontalPagination(table, true, -1, ReportTablePageOrder.AcrossThenDown); Assert.False(state.CanUndo);
        state.UpdateTableHorizontalPagination(table, false, 2, ReportTablePageOrder.DownThenAcross); Assert.False(table.HorizontalPagination); Assert.Equal(2, table.HeaderColumnCount);
        await state.UndoAsync(); var restored = (TableObject)state.SelectedComponent!; Assert.True(restored.HorizontalPagination); Assert.Equal(1, restored.HeaderColumnCount);
        await state.RedoAsync(); Assert.Equal(ReportTablePageOrder.DownThenAcross, ((TableObject)state.SelectedComponent!).PageOrder);
    }

    /// <summary>新字段在模板校验定位；直接布局也不接受负列数或未知枚举。</summary>
    [Theory]
    [InlineData(-1, 0)] [InlineData(0, 99)]
    public async Task InvalidHorizontalDefinitionsFailBeforePagination(int columns, int order)
    {
        var report = await Read(); var table = Table(report); table.HeaderColumnCount = columns; table.PageOrder = (ReportTablePageOrder)order;
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_HORIZONTAL_PAGINATION_INVALID");
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>普通表跨横向片段的ColSpan沿用原生显示文字，源表达式仍只执行一次，Matrix旧锚点策略不变。</summary>
    [Fact]
    public async Task NativeBodySpanKeepsTextAcrossHorizontalFragmentsWithoutReevaluation()
    {
        var report = await Read(); var row = Table(report).Rows[1]; row.Cells[1].ColumnSpan = 3; row.Cells.RemoveAt(2); row.Cells.RemoveAt(2);
        int spanCalls = 0; var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => { if (value == "[R1C2]") spanCalls++; return value.Trim('[', ']'); } });
        var tables = Tables(layout); Assert.Equal(4, tables.Length); Assert.Equal(1, spanCalls);
        Assert.Equal("R1C2", tables[0].Rows[1].Cells[1].Text); Assert.Equal(2, tables[0].Rows[1].Cells[1].ColumnSpan);
        Assert.Equal("R1C2", tables[1].Rows[1].Cells[1].Text); Assert.Equal(1, tables[1].Rows[1].Cells[1].ColumnSpan);
    }

    /// <summary>固定重复列中的纵向合并按原子行块切分，不在后页留下半个RowSpan。</summary>
    [Fact]
    public async Task RepeatedColumnRowSpanRemainsAtomic()
    {
        var report = await Read(); var table = Table(report); table.Rows[1].Cells[0].RowSpan = 2; table.Rows[2].Cells.RemoveAt(0);
        var tables = Tables(await Layout(report)); Assert.Equal(4, tables.Length);
        Assert.Equal(2, tables[0].Rows[1].Cells[0].RowSpan); Assert.Equal(2, tables[1].Rows[1].Cells[0].RowSpan);
        Assert.Equal("R3C1", tables[2].Rows[1].Cells[0].Text);
    }

    /// <summary>当前页余量连表头和首个明细也放不下时，先换新页而不是产生空表头页。</summary>
    [Fact]
    public async Task InsufficientCurrentPageMovesWholeFirstBlock()
    {
        var report = await Read(); report.Pages[0].Bands.Insert(0, new() { Kind = ReportBandKind.ReportTitle, Name = "Leading", Height = 15,
            Components = [new TextObject { Name = "Intro", Width = 10, Height = 2, Text = "Intro" }] });
        var layout = await Layout(report); Assert.Equal(5, layout.Pages.Count);
        Assert.Equal("Intro", Assert.Single(layout.Pages[0].Bands.SelectMany(band => band.Components)).SourceName); Assert.Equal(4, Tables(layout).Length);
    }

    /// <summary>恶意或误写原生属性必须带对象和位置拒绝，不能截断或回退为0/默认页序。</summary>
    [Theory]
    [InlineData("FixedColumns", "-1")] [InlineData("FixedColumns", "1.5")] [InlineData("FixedColumns", "NaN")]
    [InlineData("Layout", "Unknown")] [InlineData("Layout", "99")]
    public async Task MalformedNativeHorizontalValuesAreLocated(string name, string value)
    {
        var xml = XDocument.Parse(Source()); xml.Descendants("TableObject").Single().SetAttributeValue(name, value);
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString()));
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new()));
        Assert.Contains("WideTable", error.Message); Assert.Contains("行", error.Message);
    }

    /// <summary>旧null行头不会因写出新增FixedColumns=0而重开为显式0；产品标记保持历史意图。</summary>
    [Fact]
    public async Task LegacyNullHeaderIntentSurvivesNewFrxColumnAttributes()
    {
        var report = await Read(); Table(report).HeaderRowCount = null;
        var serializer = new FrxReportTemplateSerializer(); using MemoryStream buffer = new(); await serializer.WriteAsync(report, buffer, new()); buffer.Position = 0;
        Assert.Null(Table(await serializer.ReadAsync(buffer, new())).HeaderRowCount);
    }

    /// <summary>仅有原生固定列、没有FixedRows时，应明确为零固定行，不能误用产品历史单行默认。</summary>
    [Fact]
    public async Task NativeFixedColumnsWithoutFixedRowsDoesNotInventHeaderRow()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Source().Replace(" FixedRows=\"1\"", "", StringComparison.Ordinal)));
        var table = Table(await new FrxReportTemplateSerializer().ReadAsync(input, new())); Assert.Equal(0, table.HeaderRowCount); Assert.True(table.RepeatHeader);
    }

    /// <summary>贴父带或自动扩跨度宽度尚未实现时，严格模式仍拒绝，不冒充全套横向兼容。</summary>
    [Theory]
    [InlineData("PrintOnParent")] [InlineData("AdjustSpannedCellsWidth")]
    public async Task RemainingNativePaginationOptionsAreDiagnosed(string attribute)
    {
        var xml = XDocument.Parse(Source()); xml.Descendants("TableObject").Single().SetAttributeValue(attribute, "true");
        using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.ToString()));
        await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }));
    }

    /// <summary>属性面板的固定列数与页序事件实际委托状态事务，不能只改变输入框显示。</summary>
    [Fact]
    public async Task InspectorHandlersCommitFixedColumnsAndPageOrder()
    {
        var report = await Read(); var table = Table(report); DesignerState state = new(); state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        var inspector = new ArtsReport.Designer.WebAssembly.Components.PropertyInspector();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        inspector.GetType().GetProperty("State", flags)!.SetValue(inspector, state);
        inspector.GetType().GetMethod("UpdateTableFixedColumns", flags)!.Invoke(inspector, [table, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "2" }]);
        inspector.GetType().GetMethod("UpdateTablePageOrder", flags)!.Invoke(inspector, [table, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "DownThenAcross" }]);
        Assert.Equal(2, table.HeaderColumnCount); Assert.Equal(ReportTablePageOrder.DownThenAcross, table.PageOrder);
        await state.UndoAsync(); var previous = (TableObject)state.SelectedComponent!; Assert.Equal(2, previous.HeaderColumnCount); Assert.Equal(ReportTablePageOrder.AcrossThenDown, previous.PageOrder);
    }

    /// <summary>真实浏览器发现：单击超宽表也进入移动预览，零位移不得偷偷把100mm压缩成60mm。</summary>
    [Fact]
    public async Task ZeroMovePreviewDoesNotShrinkWideTable()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source(), "wide.frx"); var table = Table(state.Report); state.SelectComponent(table);
        state.PreviewMoveSelectedComponents(table, table.Left, table.Top);
        Assert.Equal(100, table.Width, 6); Assert.Equal(36, table.Height, 6); Assert.False(state.HasUnsavedChanges);
        Assert.Equal(4, (await Layout(state.Report)).Pages.Count);
    }

    /// <summary>宽表水平移动允许保留超纸宽设计，只限制左边仍可见；纯移动不改行高或列宽。</summary>
    [Fact]
    public async Task MovingWideTablePreservesDimensionsAndHasOneUndo()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source(), "wide.frx"); var table = Table(state.Report); state.SelectComponent(table);
        state.MoveComponent(table, 10, 0); Assert.Equal(10, table.Left); Assert.Equal(100, table.Width, 6);
        Assert.Equal(new[] { 4d, 8, 8, 8, 8 }, table.Rows.Select(row => Math.Round(row.Height, 6)));
        await state.UndoAsync(); Assert.Equal(0, Table(state.Report).Left); Assert.Equal(100, Table(state.Report).Width, 6);
        await state.RedoAsync(); Assert.Equal(10, Table(state.Report).Left); Assert.Equal(100, Table(state.Report).Width, 6);
    }

    /// <summary>改高度或明确扩大宽度时，横向分页表不受纸宽裁剪，但行高仍按既有比例更新。</summary>
    [Fact]
    public async Task ResizingWideTableDoesNotSilentlyFitToPaper()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source(), "wide.frx"); var table = Table(state.Report); state.SelectComponent(table);
        state.ResizeComponent(table, 120, 30); Assert.Equal(120, table.Width); Assert.Equal(30, table.Height); Assert.Equal(30, table.Rows.Sum(row => row.Height), 6);
        await state.UndoAsync(); Assert.Equal(100, Table(state.Report).Width, 6); Assert.Equal(36, Table(state.Report).Height, 6);
    }

    /// <summary>多选预览保留表格及伴随对象的相对间距，不因为超宽表套用缩放入口而破坏布局。</summary>
    [Fact]
    public async Task GroupMoveWithWideTablePreservesRelativePositions()
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source(), "wide.frx"); var table = Table(state.Report);
        TextObject label = new() { Name = "Label", Left = 5, Top = 0, Width = 10, Height = 3 }; state.Report.Pages[0].Bands[0].Components.Add(label);
        state.SelectComponent(table); state.SelectComponent(label, true); state.PreviewMoveSelectedComponents(table, 5, 0);
        Assert.Equal(5, table.Left); Assert.Equal(10, label.Left); Assert.Equal(100, table.Width, 6); Assert.Equal(10, label.Width);
    }

    /// <summary>鼠标缩放入口同样使用逻辑宽画布；左右手柄保持对边锚点，纯改高不压缩宽度。</summary>
    [Theory]
    [InlineData(ComponentResizeHandle.Right, 10, 0, 0, 110, 36)]
    [InlineData(ComponentResizeHandle.Left, 10, 0, 10, 90, 36)]
    [InlineData(ComponentResizeHandle.Left, 90, 0, 55, 45, 36)]
    [InlineData(ComponentResizeHandle.Top, 0, 0, 0, 100, 36)]
    [InlineData(ComponentResizeHandle.Bottom, 0, -6, 0, 100, 30)]
    [InlineData(ComponentResizeHandle.BottomRight, 10, -6, 0, 110, 30)]
    public async Task PointerResizeRetainsLogicalWideCanvas(ComponentResizeHandle handle, double dx, double dy, double left, double width, double height)
    {
        DesignerState state = new(); await state.OpenTemplateAsync(Source(), "wide.frx"); var table = Table(state.Report); state.SelectComponent(table);
        state.PreviewComponentResize(table, 0, 0, table.Width, table.Height, dx, dy, handle);
        Assert.Equal(left, table.Left, 6); Assert.Equal(width, table.Width, 6); Assert.Equal(height, table.Height, 6);
        Assert.Equal(height, table.Rows.Sum(row => row.Height), 6);
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static async Task<ReportDocument> Read() { using MemoryStream input = new(Encoding.UTF8.GetBytes(Source())); return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); }
    private static Task<ReportLayoutDocument> Layout(ReportDocument report) => new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => value.Trim('[', ']') });
    private static TableLayoutContent[] Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Where(component => component.Content is TableLayoutContent).Select(component => (TableLayoutContent)component.Content!).ToArray();

    private static string Source() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-horizontal.frx"));
}
