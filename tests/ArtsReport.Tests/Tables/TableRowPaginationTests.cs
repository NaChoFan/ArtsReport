using System.Text;
using ArtsReport.Core;
using ArtsReport.Compatibility.FastReport;
using ArtsReport.Layout;
using ArtsReport.Serialization;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Designer.Abstractions;

namespace ArtsReport.Tests.Tables;

/// <summary>普通表原生行分页语义，先验证能够独立于总高度触发分页，而不是只保留FRX属性。</summary>
public sealed class TableRowPaginationTests
{
    /// <summary>即使整表高度可放在一页，显式行PageBreak也应产生两片，正文只求值一次。</summary>
    [Fact]
    public async Task ExplicitBreakSplitsTableThatOtherwiseFits()
    {
        ReportDocument report = await Read("PageBreak=\"true\"", 100);
        int calls = 0;
        ReportLayoutDocument result = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => { calls++; return value.Trim('[', ']'); } });
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(4, calls);
        Assert.Equal(new[] { "R0,R1", "R2,R3" }, Tables(result).Select(table => string.Join(",", table.Rows.Select(row => row.Cells[0].Text))));
    }

    /// <summary>行组适合新页但放不下本页余量时整个移动，不能拆成半组。</summary>
    [Fact]
    public async Task KeepRowsMovesWholeGroup()
    {
        ReportDocument report = await Read("KeepRows=\"2\"", 35);
        ReportLayoutDocument result = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => value.Trim('[', ']') });
        Assert.Equal(new[] { "R0,R1", "R2,R3" }, Tables(result).Select(table => string.Join(",", table.Rows.Select(row => row.Cells[0].Text))));
    }

    /// <summary>片段首行与连续换页不能额外输出空白页，也不跳过正文行。</summary>
    [Fact]
    public async Task FirstAndConsecutiveBreaksDoNotCreateEmptyPages()
    {
        var report = await Read("PageBreak=\"true\"", 100);
        foreach (var row in Table(report).Rows) row.PageBreak = true;
        Assert.Equal(new[] { "R0", "R1", "R2", "R3" }, RowTexts(await Layout(report)));
    }

    /// <summary>保留组包含当前行，组内第二个声明不继续扩展；原模板的声明保持完整。</summary>
    [Fact]
    public async Task NestedKeepDoesNotExtendGroup()
    {
        var report = await Read("", 35); var table = Table(report);
        table.Rows = Enumerable.Range(0, 6).Select(index => new TableRow { Height = 10, Cells = [new() { Text = $"R{index}" }] }).ToList();
        table.Rows[1].KeepRows = 2; table.Rows[2].KeepRows = 3;
        Assert.Equal(new[] { "R0,R1,R2", "R3,R4,R5" }, RowTexts(await Layout(report)));
        Assert.Equal(3, table.Rows[2].KeepRows);
    }

    /// <summary>数量0/1不成组；不增加人为分页。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)]
    public async Task ZeroAndOneDoNotKeepNextRow(int count)
    {
        var report = await Read($"KeepRows=\"{count}\"", 35);
        Assert.Equal(new[] { "R0,R1,R2", "R3" }, RowTexts(await Layout(report)));
    }

    /// <summary>数量与换页声明在JSON、静态XML、FRX三个格式中均可保存，不只是布局瞬时值。</summary>
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ThreeFormatsPreserveRowDirectives(int kind)
    {
        var report = await Read("KeepRows=\"2\" PageBreak=\"true\"", 100);
        IReportTemplateSerializer serializer = kind switch { 0 => new JsonReportTemplateSerializer(), 1 => new XmlReportTemplateSerializer(), _ => new FrxReportTemplateSerializer() };
        using MemoryStream stream = new(); await serializer.WriteAsync(report, stream, new()); stream.Position = 0;
        var reopened = await serializer.ReadAsync(stream, new() { RejectUnsupportedContent = true });
        Assert.True(Table(reopened).Rows[2].PageBreak); Assert.Equal(2, Table(reopened).Rows[2].KeepRows);
        Assert.Equal(new[] { "R0,R1", "R2,R3" }, RowTexts(await Layout(reopened)));
    }

    /// <summary>非法计数保留原始属性名、对象名和行列，不能小数截断或回退为0。</summary>
    [Theory]
    [InlineData("-1")] [InlineData("1.5")] [InlineData("abc")] [InlineData("2147483648")]
    public async Task InvalidNativeCountsAreLocated(string value)
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Read($"KeepRows=\"{value}\"", 100));
        Assert.Contains("KeepRows", error.Message); Assert.Contains("Row2", error.Message); Assert.Contains("行", error.Message);
    }

    /// <summary>新页也放不下的行组明确失败，不越过页脚，也不无限换页或静默丢行。</summary>
    [Fact]
    public async Task TooTallGroupIsExplicitFailure()
    {
        var report = await Read("KeepRows=\"2\"", 15);
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>原生越界保留组的强制单行降级尚未实现，不能把钳制后的结果当作完全兼容。</summary>
    [Fact]
    public async Task OversizedDeclarationIsExplicitFailure()
    {
        var report = await Read("KeepRows=\"99\"", 100);
        Assert.Contains(new ReportTemplateValidator().Validate(report), issue => issue.Code == "TABLE_ROW_PAGINATION_INVALID");
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report)); Assert.Contains("剩余行数", error.Message);
    }

    /// <summary>关闭表格拆分时，换页点落在保留组或原子合并格中仍明确拒绝。</summary>
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task InternalBreakConflictsAreNotIgnored(bool merge)
    {
        var report = await Read("PageBreak=\"true\"", 100); var table = Table(report);
        table.CanBreak = false;
        if (merge) table.Rows[1].Cells[0].RowSpan = 2; else table.Rows[1].KeepRows = 2;
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report)); Assert.Contains("冲突", error.Message);
    }

    /// <summary>显式关闭拆分时，合并格和保留组形成更大的原子块，不能在中间断开。</summary>
    [Fact]
    public async Task MergedRowsExtendKeepGroupAtomically()
    {
        var report = await Read("", 35); var table = Table(report);
        table.CanBreak = false;
        table.Rows[1].KeepRows = 2; table.Rows[2].Cells[0].RowSpan = 2;
        Assert.Equal(new[] { "R0", "R1,R2,R3" }, RowTexts(await Layout(report)));
    }

    /// <summary>明细行前显式换页优先于首明细伴随表头规则；续页仍重复完整表头。</summary>
    [Theory]
    [InlineData(1)] [InlineData(2)]
    public async Task ExplicitBreakAtFirstDetailAllowsHeaderOnlyFirstPart(int headers)
    {
        var report = await Read("", 100); var table = Table(report);
        table.HeaderRowCount = headers; table.RepeatHeader = true; table.Rows[headers].PageBreak = true;
        Assert.Equal(headers == 1 ? new[] { "R0", "R0,R1,R2,R3" } : new[] { "R0,R1", "R0,R1,R2,R3" }, RowTexts(await Layout(report)));
    }

    /// <summary>明细分页与完整重复表头组合，每个片段都保留同一份已求值表头。</summary>
    [Fact]
    public async Task RepeatedHeaderPrecedesKeptDetailGroup()
    {
        var report = await Read("KeepRows=\"2\"", 35); var table = Table(report);
        table.HeaderRowCount = 1; table.RepeatHeader = true;
        Assert.Equal(new[] { "R0,R1", "R0,R2,R3" }, RowTexts(await Layout(report)));
    }

    /// <summary>宽表两种页序都保留强制纵向切点，不因为横向克隆丢失行指令；所有格只求值一次。</summary>
    [Theory]
    [InlineData(ReportTablePageOrder.AcrossThenDown)] [InlineData(ReportTablePageOrder.DownThenAcross)]
    public async Task HorizontalPanelsKeepExplicitBreaks(ReportTablePageOrder order)
    {
        var report = await Read("PageBreak=\"true\"", 100); var table = Table(report);
        table.Width = 100; table.Columns = [new() { Width = 50 }, new() { Width = 50 }]; table.PageOrder = order;
        for (int row = 0; row < 4; row++) table.Rows[row].Cells.Add(new() { Expression = $"R{row}B" });
        int calls = 0;
        var result = await new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => { calls++; return value.Trim('[', ']'); } });
        Assert.Equal(8, calls);
        Assert.Equal(order == ReportTablePageOrder.AcrossThenDown
            ? new[] { "R0,R1", "R0B,R1B", "R2,R3", "R2B,R3B" }
            : new[] { "R0,R1", "R2,R3", "R0B,R1B", "R2B,R3B" }, RowTexts(result));
    }

    /// <summary>属性事务单次撤销/重做，非法值和无变化不能追加撤销快照。</summary>
    [Fact]
    public async Task DesignerRowTransactionSupportsUndoRedo()
    {
        DesignerState state = new(); var table = Table(await Read("", 100));
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        state.UpdateTableRowPagination(table, table.Rows[2], true, 2);
        state.UpdateTableRowPagination(table, table.Rows[2], true, 99);
        Assert.Equal(2, table.Rows[2].KeepRows);
        state.UpdateTableRowPagination(table, table.Rows[2], true, 2);
        await state.UndoAsync(); var previous = (TableObject)state.SelectedComponent!;
        Assert.False(previous.Rows[2].PageBreak); Assert.Equal(0, previous.Rows[2].KeepRows);
        await state.RedoAsync(); var next = (TableObject)state.SelectedComponent!;
        Assert.True(next.Rows[2].PageBreak); Assert.Equal(2, next.Rows[2].KeepRows);
    }

    /// <summary>正式属性面板事件进入撤销事务，不仅更新输入框。</summary>
    [Fact]
    public async Task InspectorKeepCountUsesStateTransaction()
    {
        DesignerState state = new(); var table = Table(await Read("", 100));
        state.Report.Pages[0].Bands[0].Components.Add(table); state.SelectComponent(table);
        var inspector = new ArtsReport.Designer.WebAssembly.Components.PropertyInspector();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        inspector.GetType().GetProperty("State", flags)!.SetValue(inspector, state);
        inspector.GetType().GetMethod("UpdateTableRowKeepCount", flags)!.Invoke(inspector, [table, table.Rows[2], new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "2" }]);
        Assert.Equal(2, table.Rows[2].KeepRows);
        await state.UndoAsync(); Assert.Equal(0, ((TableObject)state.SelectedComponent!).Rows[2].KeepRows);
    }

    /// <summary>未知布尔值不能静默丢弃换页声明。</summary>
    [Fact]
    public async Task InvalidBreakBooleanIsLocated()
    {
        var error = await Assert.ThrowsAsync<ReportTemplateSerializationException>(() => Read("PageBreak=\"maybe\"", 100));
        Assert.Contains("PageBreak", error.Message); Assert.Contains("Row2", error.Message);
    }

    /// <summary>无法分页的容器或混合表格组合明确失败，防止整带短路吞掉行分页。</summary>
    [Theory]
    [InlineData("container")] [InlineData("overlap")] [InlineData("multiple")] [InlineData("bottom")]
    [InlineData("header")] [InlineData("footer")] [InlineData("overlay")]
    public async Task UnsupportedContextsDoNotSilentlyIgnoreBreaks(string context)
    {
        var report = await Read("PageBreak=\"true\"", 100); var band = report.Pages[0].Bands[0]; var table = Table(report);
        switch (context)
        {
            case "container": band.Components = [new ContainerObject { Width = 50, Height = 40, Components = [table] }]; break;
            case "overlap": band.Components.Add(new TextObject { Top = 1, Width = 10, Height = 10 }); break;
            case "multiple": band.Components.Add(new TableObject { Width = 10, Height = 10 }); break;
            case "bottom": band.PrintOnBottom = true; break;
            case "header": band.Kind = ReportBandKind.PageHeader; break;
            case "footer": band.Kind = ReportBandKind.PageFooter; break;
            case "overlay": band.Kind = ReportBandKind.Overlay; break;
        }
        await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report));
    }

    /// <summary>固定表头不允许被行分页指令切开，保留组也不能跨越重复区边界。</summary>
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task HeaderBoundaryConflictsAreExplicit(bool pageBreak)
    {
        var report = await Read("", 100); var table = Table(report); table.RepeatHeader = true; table.HeaderRowCount = 2;
        if (pageBreak) table.Rows[1].PageBreak = true; else table.Rows[1].KeepRows = 2;
        var error = await Assert.ThrowsAsync<ReportLayoutException>(() => Layout(report)); Assert.Contains("表头", error.Message);
    }

    /// <summary>保存的人工FRX样本产生四个片段，六类导出使用统一布局，不自行忽略行分页。</summary>
    [Fact]
    public async Task RegressionFixtureAndExportsKeepFourParts()
    {
        await using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Samples", "FastReport", "advanced-native-table-row-pagination.frx"));
        var report = await new FrxReportTemplateSerializer().ReadAsync(input, new() { RejectUnsupportedContent = true });
        var layout = await Layout(report); Assert.Equal(4, layout.Pages.Count);
        Assert.Equal(new[] { "编号,R1", "编号,R1", "编号,R2,R3", "编号,R2,R3" }, RowTexts(layout));
        await TablePaginationExportAssertions.VerifyFourPartsAsync(layout);
    }

    private static TableObject Table(ReportDocument report) => (TableObject)report.Pages[0].Bands[0].Components[0];
    private static Task<ReportLayoutDocument> Layout(ReportDocument report) => new ReportLayoutEngine().LayoutAsync(report, new() { EvaluateExpression = (value, _) => value.Trim('[', ']') });
    private static IEnumerable<string> RowTexts(ReportLayoutDocument layout) => Tables(layout).Select(table => string.Join(",", table.Rows.Select(row => row.Cells[0].Text)));

    private static IEnumerable<TableLayoutContent> Tables(ReportLayoutDocument layout) => layout.Pages.SelectMany(page => page.Bands).SelectMany(band => band.Components).Select(component => component.Content).OfType<TableLayoutContent>();
    private static async Task<ReportDocument> Read(string policy, double height)
    {
        string source = $"<Report><ReportPage Name=\"P\" PaperWidth=\"60\" PaperHeight=\"{height}\" LeftMargin=\"0\" RightMargin=\"0\" TopMargin=\"0\" BottomMargin=\"0\"><DataBand Name=\"D\" Height=\"151.2\"><TableObject Name=\"T\" Width=\"189\" Height=\"151.2\" FixedRows=\"0\" RepeatHeaders=\"false\"><TableColumn Width=\"189\"/>";
        for (int index = 0; index < 4; index++) source += $"<TableRow Name=\"Row{index}\" Height=\"37.8\" {(index == 2 ? policy : "")}><TableCell Text=\"[R{index}]\"/></TableRow>";
        source += "</TableObject></DataBand></ReportPage></Report>";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        return await new FrxReportTemplateSerializer().ReadAsync(stream, new() { RejectUnsupportedContent = true });
    }
}
