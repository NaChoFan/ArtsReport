using ArtsReport.Core;
using ArtsReport.Designer.WebAssembly.State;
using ArtsReport.Layout;

namespace ArtsReport.Tests.Designer.Runtime;

/// <summary>普通表正文片段与实际Table/Cell配对，保留源字符位置，不重扫或再次求值。</summary>
public sealed class DesignerRuntimeTableFragmentTests
{
    private const string Code = "EXPRESSION_RUNTIME_COMPONENT_FAILED";

    private static (DesignerState State, TableObject Table, TableCell Cell, int Character) Create(bool header = false)
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        TableCell cell = new() { Text = "🙂'标题[1+1]中间[UnsupportedRuntime([Fields.Name])]" };
        TableObject table = new() { Name = "FragmentTable", Width = 60, Height = 16, HeaderRowCount = 1,
            Columns = [new() { Width = 30 }, new() { Width = 30 }],
            Rows = [new() { Height = 8, Cells = [new() { Text = "标题" }, header ? cell : new() { Text = "正常" }] },
                new() { Height = 8, Cells = [new() { Text = "值" }, header ? new() { Text = "正常" } : cell] }] };
        page.Bands.Add(new() { Name = "Data1", Kind = ReportBandKind.Data, Height = 25,
            Components = [new ContainerObject { Name = "Box", Width = 80, Height = 22, Components = [table] }] });
        return (state, table, cell, cell.Text.IndexOf("[UnsupportedRuntime", StringComparison.Ordinal) + 1);
    }

    /// <summary>七格式实际失败定位行列及第二片段，仍选择原Cell；诊断不写保存点。</summary>
    [Theory]
    [InlineData("HTML")][InlineData("PDF")][InlineData("XLSX")][InlineData("DOCX")][InlineData("CSV")][InlineData("SVG")][InlineData("PNG")]
    public async Task SevenFormatsKeepCellAndFragment(string format)
    {
        var (state, table, cell, character) = Create(); string before = await state.CaptureSavePointAsync();
        string result = await (format switch
        {
            "HTML" => state.PreviewHtmlAsync(), "PDF" => state.ExportPdfDataUrlAsync(), "XLSX" => state.ExportXlsxDataUrlAsync(),
            "DOCX" => state.ExportDocxDataUrlAsync(), "CSV" => state.ExportCsvDataUrlAsync(),
            "SVG" => state.ExportSvgDataUrlAsync(), _ => state.ExportPngDataUrlAsync(),
        });
        Assert.Equal(string.Empty, result);
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains($"FragmentTable/行2/列2/Text/表达式2/字符{character}/运行时表达式", issue.Path);
        Assert.DoesNotContain("UnsupportedRuntime", issue.Message);
        state.SelectValidationIssue(issue); Assert.Same(table, state.SelectedComponent); Assert.Same(cell, state.SelectedTableCell);
        Assert.Equal(before, await state.CaptureSavePointAsync());
    }

    /// <summary>表头保持物理行位置；同外观替换后旧诊断不能选中替身。</summary>
    [Fact]
    public async Task HeaderAndReplacementKeepOwnership()
    {
        var (state, table, cell, character) = Create(header: true); await state.PreviewHtmlAsync();
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Contains($"行1/列2/Text/表达式2/字符{character}", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(cell, state.SelectedTableCell);
        table.Rows[0].Cells[1] = new() { Text = cell.Text };
        state.SelectReport(); state.SelectValidationIssue(issue); Assert.Null(state.SelectedTableCell); Assert.Null(state.SelectedComponent);
    }

    /// <summary>显式表达式覆盖正文或关闭表达式后，不产生未运行片段的错误位置。</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task InactiveBodyDoesNotInventFailure(bool disabled)
    {
        var (state, _, cell, _) = Create(); cell.Expression = "1+2"; cell.AllowExpressions = !disabled;
        Assert.NotEmpty(await state.PreviewHtmlAsync()); Assert.DoesNotContain(state.ValidationIssues, item => item.Code == Code);
    }

    /// <summary>新入口先于Cell及组件，原异常与一次求值保持；单独启用也能观察片段。</summary>
    [Fact]
    public async Task ObserverKeepsIdentityOrderAndSingleEvaluation()
    {
        TableCell cell = new() { Text = "A[first]B[second]" };
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [cell] }] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10, Components = [table] }] }] };
        int evaluated = 0; List<string> calls = []; InvalidOperationException original = new("synthetic-only");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        {
            EvaluateExpression = (_, _) => ++evaluated == 1 ? "ok" : throw original,
            TableCellExpressionFailure = (owner, target, position, failure) =>
            { Assert.Same(table, owner); Assert.Same(cell, target); Assert.Equal((1, cell.Text.IndexOf("[second]", StringComparison.Ordinal)), position); Assert.Same(original, failure); calls.Add("fragment"); },
            TableCellFailure = (_, _, _) => calls.Add("cell"), ComponentFailure = (_, _) => calls.Add("component"),
        }));
        Assert.Same(original, error); Assert.Equal(2, evaluated); Assert.Equal(new[] { "fragment", "cell", "component" }, calls);
    }

    /// <summary>正文求值取消不生成片段失败通知。</summary>
    [Fact]
    public async Task CancellationDoesNotNotifyFragment()
    {
        TableObject table = new() { Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [new() { Text = "[cancel]" }] }] };
        ReportDocument report = new() { Pages = [new() { Bands = [new() { Kind = ReportBandKind.Data, Height = 10, Components = [table] }] }] };
        int calls = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReportLayoutEngine().LayoutAsync(report, new()
        { EvaluateExpression = (_, _) => throw new OperationCanceledException(), TableCellExpressionFailure = (_, _, _, _) => calls++ }));
        Assert.Equal(0, calls);
    }

    /// <summary>跨表共享同一Cell仍按实际失败的后表关联片段，不借前表成功的运行上下文。</summary>
    [Fact]
    public async Task SharedCellFragmentUsesFailingTable()
    {
        DesignerState state = new(); state.Report.DataSources.Clear(); var page = state.Report.Pages[0]; page.Bands.Clear();
        TableCell shared = new() { Text = "前缀[1+1]中间[[Fields.Flag] && true]" }; List<TableObject> tables = [];
        foreach (string name in new[] { "A", "B" })
        {
            state.Report.DataSources.Add(new() { Name = name, Kind = ReportDataSourceKind.Sql, Query = "不执行" });
            TableObject table = new() { Name = "Table" + name, Width = 60, Height = 8, Columns = [new() { Width = 60 }], Rows = [new() { Height = 8, Cells = [shared] }] };
            tables.Add(table); page.Bands.Add(new() { Name = "Data" + name, Kind = ReportBandKind.Data, DataSourceName = name, Height = 10, Components = [table] });
        }
        Assert.True(await state.ApplyPreviewDataAsync("""{"version":1,"dataSources":{"A":[{"Flag":true}],"B":[{"Flag":"not-a-bool"}]}}"""));
        Assert.Equal(string.Empty, await state.PreviewHtmlAsync());
        var issue = Assert.Single(state.ValidationIssues, item => item.Code == Code);
        Assert.Equal(tables[1].Id, issue.ObjectId);
        Assert.Contains($"TableB/行1/列1/Text/表达式2/字符{shared.Text.IndexOf("[[Fields", StringComparison.Ordinal) + 1}", issue.Path);
        state.SelectValidationIssue(issue); Assert.Same(tables[1], state.SelectedComponent); Assert.Same(shared, state.SelectedTableCell);
    }

    /// <summary>Matrix角区调用的无普通表归属入口不能发出普通Table片段通知，仍传播原失败。</summary>
    [Fact]
    public void UnownedSharedCellEvaluatorDoesNotInventTableOwnership()
    {
        int calls = 0; InvalidOperationException original = new("synthetic-only");
        var error = Assert.Throws<InvalidOperationException>(() => ReportComponentLayoutFactory.CreateTableCell(new() { Text = "[failure]" }, new()
        { EvaluateExpression = (_, _) => throw original, TableCellExpressionFailure = (_, _, _, _) => calls++ }));
        Assert.Same(original, error); Assert.Equal(0, calls);
    }
}
