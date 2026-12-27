using System.Text;
using ArtsReport.Core;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Tests.Tables;

/// <summary>普通表列分页必须改变实际面板，而非仅存储原生属性。</summary>
public sealed class TableColumnPaginationTests
{
    /// <summary>整表能放下时仍遵守显式列前换页，各单元格只求值一次。</summary>
    [Fact]
    public async Task ExplicitBreakSplitsOtherwiseFittingTable()
    {
        var report = await Read("PageBreak=\"true\"", 100); int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (text, _) => { calls++; return text.Trim('[', ']'); } });
        Assert.Equal(4, calls); Assert.Equal(new[] { "C0,C1", "C2,C3" }, PanelTexts(layout));
    }

    /// <summary>在页尾放不下的完整列组移至下一面板，不能把组拆成两半。</summary>
    [Fact]
    public async Task KeepColumnsMovesWholeGroup()
    {
        var report = await Read("KeepColumns=\"2\"", 35);
        Assert.Equal(new[] { "C0,C1", "C2,C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>面板首列忽略换页声明，连续换页不产生空面板或跳过列。</summary>
    [Fact]
    public async Task FirstAndConsecutiveBreaksDoNotCreateEmptyPanels()
    {
        var report = await Read("", 100); foreach (var column in Table(report).Columns) column.PageBreak = true;
        Assert.Equal(new[] { "C0", "C1", "C2", "C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>组内嵌套声明不能传递扩大组，源声明仍保留。</summary>
    [Fact]
    public async Task NestedGroupDoesNotGrowOuterGroup()
    {
        var report = await Read("", 35); var table = Table(report); table.Width = 60;
        table.Columns = Enumerable.Range(0, 6).Select(_ => new TableColumn { Width = 10 }).ToList();
        table.Rows[0].Cells = Enumerable.Range(0, 6).Select(index => new TableCell { Text = $"C{index}" }).ToList();
        table.Columns[1].KeepColumns = 2; table.Columns[2].KeepColumns = 3;
        Assert.Equal(new[] { "C0,C1,C2", "C3,C4,C5" }, PanelTexts(await Layout(report)));
        Assert.Equal(3, table.Columns[2].KeepColumns);
    }

    /// <summary>计数0或1不保留下一列，不改变正常容量切分。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)]
    public async Task ZeroAndOneDoNotKeepNextColumn(int count)
    {
        var report = await Read($"KeepColumns=\"{count}\"", 35);
        Assert.Equal(new[] { "C0,C1,C2", "C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>三格式保留原生列声明并在重读后实际执行。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsPreserveAndRunColumnDirectives(int kind)
    {
        var report = await Read("PageBreak=\"true\" KeepColumns=\"2\"", 100);
        IReportTemplateSerializer serializer = kind switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        var reopened = await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
        Assert.True(Table(reopened).Columns[2].PageBreak); Assert.Equal(2, Table(reopened).Columns[2].KeepColumns);
        Assert.Equal(new[] { "C0,C1", "C2,C3" }, PanelTexts(await Layout(reopened)));
    }

    /// <summary>重复列参与保留组的可用容量，不能在续页丢失标题列。</summary>
    [Fact]
    public async Task RepeatedColumnsPrecedeKeptGroup()
    {
        var report = await Read("KeepColumns=\"2\"", 35); var table = Table(report);
        table.RepeatHeader = true; table.HeaderColumnCount = 1;
        Assert.Equal(new[] { "C0,C1", "C0,C2,C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>在首明细列前换页时先输出完整固定列，再在后续面板重复固定列。</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task BreakAtFirstDetailAllowsHeaderOnlyFirstPanel(int headers)
    {
        var report = await Read("", 100); var table = Table(report);
        table.RepeatHeader = true; table.HeaderColumnCount = headers; table.Columns[headers].PageBreak = true;
        Assert.Equal(headers == 1 ? new[] { "C0", "C0,C1,C2,C3" } : new[] { "C0,C1", "C0,C1,C2,C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>首面板只含固定列且恰好占满剩余宽度时允许输出，后续面板使用完整纸宽。</summary>
    [Fact]
    public async Task HeaderOnlyFirstPanelCanUseExactRemainingWidth()
    {
        var report = await Read("", 35); var table = Table(report);
        table.Left = 25; table.RepeatHeader = true; table.HeaderColumnCount = 1; table.Columns[1].PageBreak = true;
        Assert.Equal(new[] { "C0", "C0,C1,C2", "C0,C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>关闭横向分页只关闭执行，不丢失模板声明。</summary>
    [Fact]
    public async Task DisabledHorizontalPaginationKeepsMetadataWithoutExecuting()
    {
        var report = await Read("PageBreak=\"true\"", 100); Table(report).HorizontalPagination = false;
        Assert.Equal(new[] { "C0,C1,C2,C3" }, PanelTexts(await Layout(report))); Assert.True(Table(report).Columns[2].PageBreak);
    }

    /// <summary>重复开关关闭时固定列声明不生效，首明细列的换页仍作为普通切点。</summary>
    [Fact]
    public async Task DisabledRepeatDoesNotDuplicateFixedColumns()
    {
        var report = await Read("PageBreak=\"true\"", 100); Table(report).HeaderColumnCount = 1;
        Assert.Equal(new[] { "C0,C1", "C2,C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>非法原生输入定位到列名和具体属性，不能小数截断或静默关闭。</summary>
    [Theory]
    [InlineData("KeepColumns", "-1")] [InlineData("KeepColumns", "1.5")] [InlineData("KeepColumns", "abc")]
    [InlineData("KeepColumns", "2147483648")] [InlineData("PageBreak", "maybe")]
    public async Task InvalidNativeDeclarationsAreLocated(string name, string value)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Read($"{name}=\"{value}\"", 100));
        Assert.Contains(name, error.Message); Assert.Contains("Column2", error.Message); Assert.Contains("行", error.Message);
    }

    /// <summary>过宽列组、越界组和组内强制切点不静默降级成其他行为。</summary>
    [Theory]
    [InlineData("wide")] [InlineData("range")] [InlineData("break")]
    public async Task InvalidGroupsAreExplicitFailures(string problem)
    {
        var report = await Read("KeepColumns=\"2\"", problem == "wide" ? 15 : 100); var table = Table(report);
        if (problem == "range") table.Columns[2].KeepColumns = 99;
        if (problem == "break") table.Columns[3].PageBreak = true;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>固定重复列内部切点与跨越固定区的组明确拒绝。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task FixedColumnBoundaryConflictsAreExplicit(bool pageBreak)
    {
        var report = await Read("", 100); var table = Table(report); table.RepeatHeader = true; table.HeaderColumnCount = 2;
        if (pageBreak) table.Columns[1].PageBreak = true; else table.Columns[1].KeepColumns = 2;
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>行列都显式换页时，两种页序仍按最终生成顺序输出，每格只求值一次。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task BothAxesKeepActualPageOrder(ReportTablePageOrder order)
    {
        var report = await Read("PageBreak=\"true\"", 100); var table = Table(report); table.PageOrder = order;
        table.Rows = Enumerable.Range(0, 4).Select(row => new TableRow { Height = 10, PageBreak = row == 2,
            Cells = Enumerable.Range(0, 4).Select(column => new TableCell { Expression = $"R{row}C{column}" }).ToList() }).ToList();
        report.Pages[0].Bands.Add(new() { Kind = ReportBandKind.PageHeader, Height = 3, Components = [new TextObject { Name = "Page", Width = 10, Height = 2, Expression = "Page" }] });
        int calls = 0;
        var layout = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (text, context) => { if (text == "Page") return context.CurrentPageNumber; calls++; return text.Trim('[', ']'); } });
        Assert.Equal(16, calls); Assert.Equal(4, layout.Pages.Count);
        Assert.Equal(order == ReportTablePageOrder.AcrossThenDown ? new[] { "R0C0", "R0C2", "R2C0", "R2C2" } : new[] { "R0C0", "R2C0", "R0C2", "R2C2" }, Tables(layout).Select(table => table.Rows[0].Cells[0].Text));
        Assert.All(Tables(layout), table => Assert.Empty(table.ColumnPagination));
        for (int index = 0; index < 4; index++) Assert.Equal((index + 1).ToString(), ((TextLayoutContent)layout.Pages[index].Bands.SelectMany(band => band.Components).Single(component => component.SourceName == "Page").Content!).Text);
    }

    /// <summary>跨列单元格仍按原生宽表策略拆片并重复文字，不因列前换页丢失跨度覆盖部分。</summary>
    [Fact]
    public async Task SpanningCellIsSlicedAtForcedBreak()
    {
        var report = await Read("PageBreak=\"true\"", 100); var table = Table(report);
        table.Rows[0].Cells = [new() { Text = "跨列正文", ColumnSpan = 4 }];
        var tables = Tables(await Layout(report)).ToArray(); Assert.Equal(2, tables.Length);
        Assert.All(tables, panel => { Assert.Equal(2, panel.Rows[0].Cells[0].ColumnSpan); Assert.Equal("跨列正文", panel.Rows[0].Cells[0].Text); });
    }

    /// <summary>纯分页编辑不归一化旧列宽，且非法与无变化输入不产生额外撤销。</summary>
    [Fact]
    public async Task DesignerTransactionPreservesWidthsAndUndo()
    {
        var table = Table(await Read("", 100)); table.Width = 80; DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableColumnPagination(table, 2, true, 2); Assert.All(table.Columns, column => Assert.Equal(10, column.Width, 6));
        state.UpdateTableColumnPagination(table, 2, true, 2); state.UpdateTableColumnPagination(table, 2, false, 99);
        await state.UndoAsync(); var previous = (TableObject)state.SelectedComponent!; Assert.False(previous.Columns[2].PageBreak); Assert.Equal(0, previous.Columns[2].KeepColumns);
        await state.RedoAsync(); var next = (TableObject)state.SelectedComponent!; Assert.True(next.Columns[2].PageBreak); Assert.Equal(2, next.Columns[2].KeepColumns);
    }

    /// <summary>属性面板提交到统一状态入口，缺失列在单次事务补齐，撤销后恢复原始空定义。</summary>
    [Fact]
    public async Task InspectorCanEditLegacyImplicitColumns()
    {
        var table = Table(await Read("", 100)); table.Columns.Clear(); DesignerState state = new();
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        var inspector = new ArtsReport.Designer.WebAssembly.Components.PropertyInspector();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        inspector.GetType().GetProperty("State", flags)!.SetValue(inspector, state);
        inspector.GetType().GetMethod("UpdateTableColumnKeepCount", flags)!.Invoke(inspector, [table, 2, new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "2" }]);
        Assert.Equal(4, table.Columns.Count); Assert.Equal(2, table.Columns[2].KeepColumns);
        await state.UndoAsync(); Assert.Empty(((TableObject)state.SelectedComponent!).Columns);
    }

    /// <summary>Core直接传入非法计数时校验器和运行时都不能忽略。</summary>
    [Fact]
    public async Task NegativeModelCountIsInvalid()
    {
        var report = await Read("", 100); Table(report).Columns[2].KeepColumns = -1;
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_COLUMN_PAGINATION_INVALID");
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>真实文件样本按两种页序生成相同四个行列片段，六格式使用同一分页结果。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task FixtureAndSixExportsKeepFourParts(ReportTablePageOrder order)
    {
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-column-pagination.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true }); Table(report).PageOrder = order;
        var layout = await Layout(report);
        Assert.Equal(order == ReportTablePageOrder.AcrossThenDown ? new[] { "A1", "B1", "A2", "B2" } : new[] { "A1", "A2", "B1", "B2" }, Tables(layout).Select(table => table.Rows[1].Cells[1].Text));
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout);
    }

    /// <summary>缺失的列定义仍是有效逻辑列，保留组可以覆盖它们，不能只按Columns声明数拒绝。</summary>
    [Fact]
    public async Task KeepCountUsesLogicalColumnsNotJustDeclaredColumns()
    {
        var report = await Read("", 35); var table = Table(report);
        table.Columns.RemoveRange(1, 3); table.Columns[0].KeepColumns = 2;
        Assert.Equal(new[] { "C0,C1,C2", "C3" }, PanelTexts(await Layout(report)));
    }

    /// <summary>无法拆分的容器、固定区域、混合表格和贴底组合必须报错，不静默吞掉列换页。</summary>
    [Theory]
    [InlineData("container")] [InlineData("multiple")] [InlineData("bottom")]
    [InlineData("header")] [InlineData("footer")] [InlineData("overlay")]
    public async Task UnsupportedContextsDoNotIgnoreColumnBreaks(string context)
    {
        var report = await Read("PageBreak=\"true\"", 100); var table = Table(report); var band = report.Pages[0].Bands[0];
        switch (context)
        {
            case "container": band.Components = [new ContainerObject { Width = 40, Height = 10, Components = [table] }]; break;
            case "multiple": band.Components.Add(new TableObject { Width = 10, Height = 10 }); break;
            case "bottom": band.PrintOnBottom = true; break;
            case "header": band.Kind = ReportBandKind.PageHeader; break;
            case "footer": band.Kind = ReportBandKind.PageFooter; break;
            case "overlay": band.Kind = ReportBandKind.Overlay; break;
        }
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>已解析运行列宽参与保留容量，不继续用设计宽度切分。</summary>
    [Fact]
    public async Task WidthConstraintsAreAppliedBeforeKeptPanels()
    {
        var report = await Read("KeepColumns=\"2\"", 35); var table = Table(report);
        table.Columns[0].MinWidth = 15;
        var layout = await Layout(report); Assert.Equal(new[] { "C0,C1", "C2,C3" }, PanelTexts(layout));
        Assert.Equal(15, Tables(layout).First().ColumnWidths[0], 6); Assert.Equal(10, table.Columns[0].Width, 6);
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static Task<ReportLayoutDocument> Layout(ReportDocument report) => new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (text, _) => text.Trim('[', ']') });
    private static IEnumerable<TableLayoutContent> Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>();
    private static IEnumerable<string> PanelTexts(ReportLayoutDocument layout) => Tables(layout).Select(table => string.Join(",", table.Rows[0].Cells.Select(cell => cell.Text)));
    private static async Task<ReportDocument> Read(string policy, double width)
    {
        string source = $"<Report><ReportPage Name=\"P\" PaperWidth=\"{width}\" PaperHeight=\"100\" LeftMargin=\"0\" RightMargin=\"0\" TopMargin=\"0\" BottomMargin=\"0\"><DataBand Name=\"D\" Height=\"37.8\"><TableObject Name=\"T\" Width=\"151.2\" Height=\"37.8\" FixedRows=\"0\" FixedColumns=\"0\" RepeatHeaders=\"false\">";
        for (int column = 0; column < 4; column++) source += $"<TableColumn Name=\"Column{column}\" Width=\"37.8\" {(column == 2 ? policy : "")}/>";
        source += "<TableRow Height=\"37.8\">";
        for (int column = 0; column < 4; column++) source += $"<TableCell Text=\"[C{column}]\"/>";
        source += "</TableRow></TableObject></DataBand></ReportPage></Report>";
        using MemoryStream input = new(Encoding.UTF8.GetBytes(source));
        return await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
    }
}
